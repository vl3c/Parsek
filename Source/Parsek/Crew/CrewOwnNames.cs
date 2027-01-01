using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The kerbals aboard a recorded ship by their own names, for the view through a kerbal's eyes, which
    /// stays with one kerbal (docs/dev/design-far-watch.md 7.12). The ship snapshots write a stand-in's seat
    /// under the name of the kerbal it is held for and keep the pair beside the seats
    /// (<see cref="KerbalsModule.ReadSeatRecord(ConfigNode)"/>), without saying which seat it was. Pure; the
    /// snapshots and the recorded seats it reads are never changed.
    /// </summary>
    internal static class CrewOwnNames
    {
        /// <summary>
        /// The recorded seats with each kerbal's own name: the list itself when it has them. In an older
        /// layout the stand-ins of the flight's record take the seats under their kerbal's name in order, and
        /// the kerbal himself keeps the last (as <see cref="KerbalsModule.SeatStandInsWhoFlew"/> does).
        /// </summary>
        internal static List<CrewSeating> Seatings(List<CrewSeating> list, ConfigNode start, ConfigNode end)
        {
            if (list == null || !list.Exists(IsWithoutOwnNames)) return list;
            List<KeyValuePair<string, string>> record = KerbalsModule.ReadSeatRecord(start, end);
            return record.Count == 0 ? list
                : list.ConvertAll(layout => IsWithoutOwnNames(layout) ? Named(layout, record) : layout);
        }

        private static bool IsWithoutOwnNames(CrewSeating layout)
            => layout != null && !layout.IsRaw && !layout.NamesStandIns;

        private static CrewSeating Named(CrewSeating layout, List<KeyValuePair<string, string>> record)
        {
            var left = new List<KeyValuePair<string, string>>(record);
            return new CrewSeating
            {
                UT = layout.UT,
                Seats = layout.Seats.ConvertAll(seat =>
                {
                    string standIn = KerbalsModule.TakeStandInOf(left, seat.Kerbal);
                    return standIn == null ? seat
                        : new CabinSeat { PartPid = seat.PartPid, Seat = seat.Seat, Kerbal = standIn, StandsInFor = seat.Kerbal };
                })
            };
        }

        /// <summary>
        /// Reads the crew of one <c>PART</c> node of <paramref name="snapshot"/> by own names, in the node's
        /// order. Who <paramref name="opening"/>, the first recorded seats, has in a part is that part's;
        /// the stand-ins left over take the other seats under their kerbal's name in order.
        /// </summary>
        internal static Func<ConfigNode, string[]> OfSnapshot(ConfigNode snapshot, CrewSeating opening)
        {
            List<KeyValuePair<string, string>> record = KerbalsModule.ReadSeatRecord(snapshot);
            if (record.Count == 0) return part => part.GetValues("crew");

            ConfigNode[] parts = snapshot.GetNodes("PART");
            var crews = new Dictionary<ConfigNode, string[]>();
            var named = new List<bool[]>();
            List<CabinSeat> seats = opening != null && opening.NamesStandIns
                ? new List<CabinSeat>(opening.Seats) : new List<CabinSeat>();
            for (int p = 0; p < parts.Length; p++)
            {
                string[] crew = parts[p].GetValues("crew");
                var known = new bool[crew.Length];
                string pid = parts[p].GetValue("persistentId");
                for (int i = 0; i < crew.Length; i++)
                {
                    string name = crew[i];
                    int at = seats.FindIndex(s => s.PartPid.ToString(CultureInfo.InvariantCulture) == pid
                        && string.Equals(s.SnapshotName, name, StringComparison.Ordinal));
                    if (at < 0) continue;
                    CabinSeat seat = seats[at];
                    seats.RemoveAt(at);
                    known[i] = true;
                    crew[i] = seat.Kerbal;
                    record.RemoveAll(r => r.Key == seat.StandsInFor && r.Value == seat.Kerbal);
                }
                crews[parts[p]] = crew;
                named.Add(known);
            }
            for (int p = 0; p < parts.Length; p++)
            {
                string[] crew = crews[parts[p]];
                for (int i = 0; i < crew.Length; i++)
                    if (!named[p][i]) crew[i] = KerbalsModule.TakeStandInOf(record, crew[i]) ?? crew[i];
            }
            return part => crews.TryGetValue(part, out string[] crew) ? crew : part.GetValues("crew");
        }
    }
}
