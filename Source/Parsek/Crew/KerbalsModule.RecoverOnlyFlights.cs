using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Recover-only flights in the career-log re-assert (todo REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET):
    // a crewed vessel recovered with no recording owning the recovery (launched and recovered on
    // the pad, its idle tree auto-discarded) leaves no KerbalExperience row, so a rewind lost its
    // career-log entry for good. Its untagged ExperienceGained event stays in the committed
    // milestone store, and its funds refund stays in the ledger as an untagged Recovery row at the
    // same UT. Together they restore the entry, which carries no XP.
    internal partial class KerbalsModule
    {
        /// <summary>
        /// How close (seconds) a recover-only ExperienceGained event and an untagged
        /// <see cref="FundsEarningSource.Recovery"/> row must be to read as one recovery. Both
        /// are stamped from the same <c>Planetarium.GetUniversalTime()</c> inside one stock
        /// recovery, so they match exactly; the tolerance only absorbs float round-trips. Two
        /// recoveries never land this close.
        /// </summary>
        internal const double RecoverOnlyFundsMatchToleranceSeconds = 0.05;

        /// <summary>
        /// The UTs of the walked, untagged <see cref="FundsEarningSource.Recovery"/> rows: each
        /// is a player recovery no recording owned (an owned recovery's funds row carries the
        /// owner's id, and a Re-Fly attempt's row goes with the attempt on Discard). Rebuilt
        /// every walk (cleared in <see cref="Reset"/>), from exactly the rows that walk read, so
        /// a recover-only flight is restored on the same walks and with the same reach as the
        /// ledger's own KerbalExperience rows: a cutoff walk's crew recompute resets the module
        /// and replays only crew rows, and the re-assert acts on the full-timeline walks.
        /// </summary>
        private readonly List<double> untaggedRecoveryFundsUTs = new List<double>();

        /// <summary>Walk hook: remembers an untagged recovery funds row's UT.</summary>
        private void NoteUntaggedRecoveryFunds(GameAction action)
        {
            if (action.Type != GameActionType.FundsEarning
                || action.FundsSource != FundsEarningSource.Recovery
                || !string.IsNullOrEmpty(action.RecordingId))
                return;
            untaggedRecoveryFundsUTs.Add(action.UT);
        }

        /// <summary>Counters of one <see cref="ResolveRecoverOnlyFlights"/> scan.</summary>
        internal struct RecoverOnlyScan
        {
            /// <summary>Untagged ExperienceGained events whose last flight is all empty-target Recover.</summary>
            public int RecoverOnlyEvents;
            /// <summary>Recover-only events with no untagged recovery funds row at their UT: skipped.</summary>
            public int Unmatched;
        }

        /// <summary>
        /// Pure: true when every entry is a <c>Recover</c> with no target. Decompile-verified
        /// (KSP 1.12.5 <c>KerbalRoster.ExperienceAddFlight</c>): an entry with an empty target
        /// is skipped when XP is scored, and only a group whose LAST entry is <c>Die</c> resets
        /// the score, so such a set adds no XP wherever it lands in a flight group of its own.
        /// </summary>
        internal static bool IsRecoverOnlyEntrySet(IReadOnlyList<KerbalCareerLogEntry> entries)
        {
            if (entries == null || entries.Count == 0)
                return false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.Equals(entries[i].Type, "Recover", StringComparison.Ordinal))
                    return false;
                if (!string.IsNullOrEmpty(entries[i].Target))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Pure: the entries of the flight the recovery closed, the run under the LAST entry's
        /// flight number. A lab visit puts earlier runs of the same trip in the event too (GAP4-3).
        /// </summary>
        internal static List<KerbalCareerLogEntry> LastFlightEntries(List<KerbalCareerLogEntry> entries)
        {
            return entries == null || entries.Count == 0
                ? entries
                : entries.FindAll(e => e.Flight == entries[entries.Count - 1].Flight);
        }

        /// <summary>
        /// Pure: the recover-only career-log entries, per kerbal, that existing data proves.
        /// An event counts only when it is an untagged ExperienceGained whose last flight's
        /// entries (<see cref="LastFlightEntries"/>) are all empty-target <c>Recover</c> (<see cref="IsRecoverOnlyEntrySet"/>) AND an untagged
        /// recovery funds row sits at its UT: that row is the proof no recording owned the
        /// recovery, so no ledger row can hold it and no Re-Fly can need to erase it. Tagged
        /// events, flights with any other entry (their XP belongs to the ledger) and unmatched
        /// recover-only events are left out. Duplicates (the same event in the live list and
        /// in a milestone) collapse.
        /// </summary>
        internal static Dictionary<string, List<KerbalCareerLogEntry>> ResolveRecoverOnlyFlights(
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<double> untaggedRecoveryFundsUTs,
            out RecoverOnlyScan scan)
        {
            scan = default(RecoverOnlyScan);
            var result = new Dictionary<string, List<KerbalCareerLogEntry>>(StringComparer.Ordinal);
            if (events == null || events.Count == 0
                || untaggedRecoveryFundsUTs == null || untaggedRecoveryFundsUTs.Count == 0)
                return result;

            var seen = new Dictionary<string, HashSet<KerbalCareerLogEntry>>(StringComparer.Ordinal);
            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];
                if (evt.eventType != GameStateEventType.ExperienceGained
                    || !string.IsNullOrEmpty(evt.recordingId)
                    || string.IsNullOrEmpty(evt.key))
                    continue;

                var action = GameStateEventConverter.ConvertEvent(evt, null);
                if (action == null || string.IsNullOrEmpty(action.KerbalCareerEntries))
                    continue;
                var entries = LastFlightEntries(KerbalCareerLogEntry.ParseSet(action.KerbalCareerEntries));
                if (!IsRecoverOnlyEntrySet(entries))
                    continue;

                scan.RecoverOnlyEvents++;
                if (!HasUtWithin(untaggedRecoveryFundsUTs, evt.ut, RecoverOnlyFundsMatchToleranceSeconds))
                {
                    scan.Unmatched++;
                    continue;
                }

                HashSet<KerbalCareerLogEntry> kerbalSeen;
                if (!seen.TryGetValue(evt.key, out kerbalSeen))
                {
                    kerbalSeen = new HashSet<KerbalCareerLogEntry>();
                    seen[evt.key] = kerbalSeen;
                    result[evt.key] = new List<KerbalCareerLogEntry>();
                }
                for (int e = 0; e < entries.Count; e++)
                {
                    if (kerbalSeen.Add(entries[e]))
                        result[evt.key].Add(entries[e]);
                }
            }

            foreach (var list in result.Values)
                list.Sort((a, b) => a.Flight.CompareTo(b.Flight));
            return result;
        }

        private static bool HasUtWithin(IReadOnlyList<double> uts, double ut, double tolerance)
        {
            for (int i = 0; i < uts.Count; i++)
            {
                if (Math.Abs(uts[i] - ut) <= tolerance)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: which of a kerbal's proven recover-only entries the re-assert appends. An
        /// entry the roster already holds is skipped silently. An entry whose flight number the
        /// roster or the ledger already uses for another flight is skipped and counted in
        /// <paramref name="flightNumberTaken"/>: after a rewind a new flight can reuse the
        /// number, and appending into that group could land after its <c>Die</c> entry and
        /// cancel stock's death reset (the guard <see cref="ResolveMissingCareerEntries"/>
        /// keeps for ledger entries).
        /// </summary>
        internal static List<KerbalCareerLogEntry> ResolveRecoverOnlyAppends(
            IReadOnlyList<KerbalCareerLogEntry> recoverOnlyEntries,
            IReadOnlyList<KerbalCareerLogEntry> rosterEntries,
            KerbalCareerEntries ledgerEntries,
            out int flightNumberTaken)
        {
            flightNumberTaken = 0;
            var appends = new List<KerbalCareerLogEntry>();
            if (recoverOnlyEntries == null || recoverOnlyEntries.Count == 0)
                return appends;

            var present = new HashSet<KerbalCareerLogEntry>();
            var usedFlights = new HashSet<int>();
            if (rosterEntries != null)
            {
                for (int i = 0; i < rosterEntries.Count; i++)
                {
                    present.Add(rosterEntries[i]);
                    usedFlights.Add(rosterEntries[i].Flight);
                }
            }
            if (ledgerEntries != null)
            {
                foreach (var entry in ledgerEntries.Entries)
                    usedFlights.Add(entry.Flight);
            }

            for (int i = 0; i < recoverOnlyEntries.Count; i++)
            {
                var entry = recoverOnlyEntries[i];
                if (present.Contains(entry))
                    continue;
                if (usedFlights.Contains(entry.Flight))
                {
                    flightNumberTaken++;
                    continue;
                }
                appends.Add(entry);
            }
            return appends;
        }

        /// <summary>
        /// The proven recover-only entries for this walk: the committed milestones' and the
        /// live store's untagged ExperienceGained events matched against this walk's untagged
        /// recovery funds rows. Empty (and nothing read) when the walk saw no such row.
        /// </summary>
        private Dictionary<string, List<KerbalCareerLogEntry>> CollectRecoverOnlyFlights(
            out RecoverOnlyScan scan)
        {
            scan = default(RecoverOnlyScan);
            if (untaggedRecoveryFundsUTs.Count == 0)
                return new Dictionary<string, List<KerbalCareerLogEntry>>(StringComparer.Ordinal);
            var events = GameStateStore.CollectUntaggedEvents(GameStateEventType.ExperienceGained);
            return ResolveRecoverOnlyFlights(events, untaggedRecoveryFundsUTs, out scan);
        }

        private static string FormatFlightNumbers(IReadOnlyList<KerbalCareerLogEntry> entries)
        {
            var parts = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
                parts.Add(entries[i].Flight.ToString(CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }
    }
}
