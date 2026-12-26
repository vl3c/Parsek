using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One row of the player's ledger that reached a once-ever stock milestone.</summary>
    internal struct PublicMilestone
    {
        /// <summary>As the ledger spells it.</summary>
        internal string MilestoneId;
        internal double UT;
        /// <summary>The flight the ledger books it to; empty when none was flown.</summary>
        internal string RecordingId;
        /// <summary>No flight shows it, whatever covers its date: Parsek was not installed, or the flight that
        /// earned it was discarded.</summary>
        internal bool NeverShown;
        /// <summary><see cref="StandingMilestone.InOrbit"/>.</summary>
        internal bool InOrbit;
        /// <summary>As <see cref="StandingMilestone.Coast"/>.</summary>
        internal CoastToBody Coast;
    }

    /// <summary>
    /// The dates a player shares (design 7.8): one for each moment a milestone was reached at, each with
    /// the flight that shows it and the number of the standing it was first shared in.
    ///
    /// <para>A date with no flight is shared too and scores nothing. One of a flight that is not shared
    /// now is left out: it comes with its flight. One of a flight that is shared as it was last shared
    /// (R3E-27) stays as it was.</para>
    /// </summary>
    internal sealed class MilestoneTable
    {
        private readonly struct FlownSpan
        {
            internal readonly string Id;
            internal readonly double StartUT;
            internal readonly double EndUT;
            internal readonly bool Shared;

            internal FlownSpan(PublicRecording rec, bool shared)
            {
                Id = rec.Id;
                StartUT = rec.StartUT;
                EndUT = rec.EndUT;
                Shared = shared;
            }

            internal bool Covers(double ut)
            {
                return StartUT <= ut && ut <= EndUT;
            }
        }

        /// <summary>By id, then by date.</summary>
        internal readonly List<StandingMilestone> Rows = new List<StandingMilestone>();
        /// <summary>How many of <see cref="Rows"/> name no flight.</summary>
        internal int WithoutFlight;
        /// <summary>Rows of flights that are not shared now, and rows no race file can hold.</summary>
        internal int LeftOut;

        private MilestoneTable()
        {
        }

        /// <param name="carried">The dates that the newest standing has with the flights that stay as they were in it.</param>
        /// <param name="firstShared">The number each date was first shared under, by <see cref="KeyOf"/>. Every
        /// standing the player keeps counts, not the newest alone: a date that was away while an older save
        /// was open is not a new one.</param>
        /// <param name="nextSeq">The number of the standing this is for.</param>
        internal static MilestoneTable Build(PublicState state, List<StandingMilestone> carried, IReadOnlyDictionary<string, int> firstShared,
            int nextSeq)
        {
            var table = new MilestoneTable();
            var flights = new List<FlownSpan>();
            foreach (PublicRecording rec in state.Recordings)
                flights.Add(new FlownSpan(rec, true));
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                foreach (PublicRecording rec in held.Recordings ?? new PublicRecording[0])
                    flights.Add(new FlownSpan(rec, false));
            }
            var shared = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlownSpan flight in flights)
            {
                if (flight.Shared)
                    shared.Add(flight.Id);
            }

            var byDate = new Dictionary<string, StandingMilestone>(StringComparer.Ordinal);
            foreach (StandingMilestone row in carried)
                byDate[DateOf(row)] = row;
            foreach (PublicMilestone row in state.Milestones)
            {
                string flight = row.NeverShown ? ""
                    : !string.IsNullOrEmpty(row.RecordingId) ? row.RecordingId
                    : FlightAt(row, flights, firstShared);
                // While its mission is flown on, a coasting ship's fly-by has the date stock saw and no flight. The
                // standing has it already, with the date of the orbit.
                if (flight.Length == 0 && carried.Exists(c => c.Coast != null && c.MilestoneId == row.MilestoneId && c.Coast.IsDateOf(c.UT, row.UT)))
                    continue;
                if ((flight.Length > 0 && !shared.Contains(flight)) || !CanBeShared(row))
                {
                    if (!carried.Exists(c => KeyOf(c) == KeyOf(row.MilestoneId, row.UT, flight)))
                        table.LeftOut++;
                    continue;
                }
                var found = new StandingMilestone
                {
                    MilestoneId = row.MilestoneId, UT = row.UT, RecordingId = flight, InOrbit = row.InOrbit, Coast = row.Coast
                };
                found.Since = firstShared.TryGetValue(KeyOf(found), out int since) ? since : nextSeq;
                string date = DateOf(found);
                StandingMilestone there;
                if (!byDate.TryGetValue(date, out there) || GoesBefore(found, there))
                    byDate[date] = found;
            }

            foreach (StandingMilestone row in byDate.Values)
            {
                if (row.RecordingId.Length == 0)
                    table.WithoutFlight++;
                table.Rows.Add(row);
            }
            table.Rows.Sort((a, b) =>
            {
                int order = string.CompareOrdinal(a.MilestoneId, b.MilestoneId);
                return order != 0 ? order : a.UT.CompareTo(b.UT);
            });
            return table;
        }

        /// <summary>Of two rows of one date the one with a flight, then the one shared first, then the lower id:
        /// the order the ledger has them in does not show.</summary>
        private static bool GoesBefore(StandingMilestone a, StandingMilestone b)
        {
            if (a.RecordingId.Length == 0 || b.RecordingId.Length == 0)
                return b.RecordingId.Length == 0 && a.RecordingId.Length > 0;
            return a.Since != b.Since ? a.Since < b.Since : string.CompareOrdinal(a.RecordingId, b.RecordingId) < 0;
        }

        /// <summary>One date and the flight that shows it, as text. Of the text of the number, because that is
        /// what a standing holds of it.</summary>
        internal static string KeyOf(StandingMilestone row)
        {
            return KeyOf(row.MilestoneId, row.UT, row.RecordingId);
        }

        /// <summary>The date alone: a standing has it once.</summary>
        internal static string DateOf(StandingMilestone row)
        {
            return KeyOf(row.MilestoneId, row.UT, "");
        }

        private static string KeyOf(string milestoneId, double ut, string recordingId)
        {
            return milestoneId + "\n" + ut.ToString("R", CultureInfo.InvariantCulture) + "\n" + recordingId;
        }

        /// <summary>
        /// The flight that was being recorded at a date the ledger books to none; empty when there was none.
        /// A fly-by of a ship nobody was flying does not come here: its ship is known (<see cref="CoastToBody"/>).
        ///
        /// <para>The one the date was shared with before stays, whatever was flown since: with another it
        /// would look like a new date. A recording begins and ends at a sample, so one that ends just
        /// before the date does when none covers it.</para>
        /// </summary>
        private static string FlightAt(PublicMilestone row, List<FlownSpan> flights, IReadOnlyDictionary<string, int> firstShared)
        {
            var best = new FlownSpan();
            int bestSince = int.MaxValue;
            foreach (FlownSpan flight in flights)
            {
                if (!(flight.StartUT - FlightCover.SlackSeconds <= row.UT && row.UT <= flight.EndUT + FlightCover.SlackSeconds))
                    continue;
                int since;
                if (!firstShared.TryGetValue(KeyOf(row.MilestoneId, row.UT, flight.Id), out since))
                    since = int.MaxValue;
                int order = best.Id == null ? -1 : since.CompareTo(bestSince);
                if (order == 0)
                    order = best.Covers(row.UT).CompareTo(flight.Covers(row.UT));
                if (order == 0)
                    order = best.Shared.CompareTo(flight.Shared);
                if (order == 0)
                    order = flight.StartUT.CompareTo(best.StartUT);
                if (order < 0 || (order == 0 && string.CompareOrdinal(flight.Id, best.Id) < 0))
                {
                    best = flight;
                    bestSince = since;
                }
            }
            return best.Id ?? "";
        }

        // A planet pack can name its bodies as it likes, and one row that does not read back would keep the
        // whole standing from being shared.
        private static bool CanBeShared(PublicMilestone row)
        {
            return !string.IsNullOrEmpty(row.MilestoneId) && row.MilestoneId == row.MilestoneId.Trim()
                && RaceNames.FitsCfgValue(row.MilestoneId) && !double.IsNaN(row.UT) && !double.IsInfinity(row.UT);
        }
    }
}
