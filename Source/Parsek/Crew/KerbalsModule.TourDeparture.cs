using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A tourist whose tour is over leaves the roster (todo TOURIST-LEFT-AFTER-REWOUND-TOUR), as stock sends him home the first time.
    internal partial class KerbalsModule : IResourceModule
    {
        /// <summary>What becomes of one tourist once his tour is over.</summary>
        internal enum TourDeparture
        {
            /// <summary>Not on the roster, or no tourist (any more): nothing to do.</summary>
            NotATourist,
            /// <summary>His tour still runs: his contract was not ended.</summary>
            TourNotOver,
            /// <summary>A committed flight holds him now: he leaves once the hold is over.</summary>
            WaitsForFlight,
            /// <summary>Aboard a ship: marked toured, so stock sends him home at its recovery.</summary>
            WaitsForRecovery,
            Leaves
        }

        /// <summary>
        /// Stock ends a tour in two steps (decompiled 1.12.5): the contract's end marks a tourist who
        /// is Assigned as toured and removes any other (<c>TourismContract.ClearKerbalsSoft</c>),
        /// and the recovery of his ship removes a toured one
        /// (<c>ScenarioContractEvents.TouristDepartures</c>). After a rewind neither runs again.
        /// <paramref name="aboardAnyVessel"/> is read last. Pure.
        /// </summary>
        internal static TourDeparture DecideTourDeparture(
            ProtoCrewMember.KerbalType? type, bool tourOver, bool heldNow, Func<bool> aboardAnyVessel)
        {
            if (type != ProtoCrewMember.KerbalType.Tourist)
                return TourDeparture.NotATourist;
            if (!tourOver)
                return TourDeparture.TourNotOver;
            if (heldNow)
                return TourDeparture.WaitsForFlight;
            return aboardAnyVessel == null || aboardAnyVessel()
                ? TourDeparture.WaitsForRecovery : TourDeparture.Leaves;
        }

        /// <summary>
        /// The tourists whose tour is over: a tour that ended names them and none that still runs
        /// does. <c>hasToured</c> can not answer it: stock sets it in flight, once every stop is
        /// reached, while the contract stays Active until the tourist is home
        /// (<c>KerbalTourParameter</c>, decompiled 1.12.5). Pure.
        /// </summary>
        internal static HashSet<string> TouristsWhoseTourIsOver(
            IEnumerable<KeyValuePair<bool, IEnumerable<string>>> toursByEnded)
        {
            var over = new HashSet<string>(StringComparer.Ordinal);
            var running = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tour in toursByEnded)
                if (tour.Value != null)
                    (tour.Key ? over : running).UnionWith(tour.Value);
            over.ExceptWith(running);
            return over;
        }

        /// <summary>
        /// Sends home the tourists among <paramref name="names"/> whose tour is over, with the crew
        /// events suppressed: stock's own removal was booked the first time. One who has to wait is
        /// marked toured, as stock's end of the contract does. Returns how many left.
        /// </summary>
        internal static int DepartTourists(
            KerbalRoster roster, IEnumerable<string> names, Func<string, bool> isTourOver, Func<string, bool> isHeldNow,
            Func<HashSet<string>> readCrewAboard, string why)
        {
            if (roster == null || names == null)
                return 0;
            int left = 0, waitFlight = 0, waitRecovery = 0;
            HashSet<string> aboard = null;
            foreach (string name in new List<string>(names))
            {
                ProtoCrewMember pcm = string.IsNullOrEmpty(name) ? null : roster[name];
                bool tourOver = pcm != null && pcm.type == ProtoCrewMember.KerbalType.Tourist && isTourOver(name);
                if (tourOver)
                    pcm.hasToured = true;
                switch (DecideTourDeparture(pcm?.type, tourOver,
                    isHeldNow == null || isHeldNow(name),
                    () => (aboard ?? (aboard = readCrewAboard())).Contains(name)))
                {
                    case TourDeparture.WaitsForFlight: waitFlight++; break;
                    case TourDeparture.WaitsForRecovery: waitRecovery++; break;
                    case TourDeparture.Leaves:
                        ProtoCrewMember.RosterStatus was = pcm.rosterStatus;
                        using (SuppressionGuard.Crew())
                            roster.Remove(pcm);
                        left++;
                        ParsekLog.Info(Tag,
                            $"Tourist '{name}' went home for good ({why}; was {was}, aboard no ship, no flight holds him)");
                        break;
                }
            }
            if (left + waitFlight + waitRecovery > 0)
                ParsekLog.VerboseOnChange(Tag, "tour-departures|" + why,
                    left.ToString(CultureInfo.InvariantCulture) + "|" + waitFlight.ToString(CultureInfo.InvariantCulture)
                        + "|" + waitRecovery.ToString(CultureInfo.InvariantCulture),
                    $"Tour departures ({why}): left={left.ToString(CultureInfo.InvariantCulture)} "
                    + $"heldByAFlight={waitFlight.ToString(CultureInfo.InvariantCulture)} "
                    + $"aboardAShip={waitRecovery.ToString(CultureInfo.InvariantCulture)}");
            return left;
        }

        /// <summary>
        /// The tourists of the committed timeline whose tour ended before their hold did (a tour
        /// cancelled in flight): they leave when the hold is over. <paramref name="readToursOver"/>
        /// returns null while stock's contracts are not loaded, and then nobody leaves.
        /// </summary>
        internal int DepartTouredPassengers(
            KerbalRoster roster, Func<HashSet<string>> readToursOver, Func<HashSet<string>> readCrewAboard)
        {
            List<string> names = null;
            foreach (var kvp in reservations)
                if (kvp.Value != null && kvp.Value.IsTouristPassenger)
                    (names ?? (names = new List<string>())).Add(kvp.Key);
            HashSet<string> over = names == null ? null : readToursOver();
            return over == null ? 0
                : DepartTourists(roster, names, over.Contains, IsReservedNow, readCrewAboard, "his flight is over");
        }
    }
}
