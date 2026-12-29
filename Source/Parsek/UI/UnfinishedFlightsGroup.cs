using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Phase 5 of Rewind-to-Staging (design §5.11). Virtual UI group surfacing
    /// every recording that currently satisfies
    /// <see cref="EffectiveState.IsListedUnfinishedFlight"/>: open flights that crashed, are
    /// falling, or whose landing is only predicted.
    ///
    /// <para>
    /// This group is NOT stored in <see cref="GroupHierarchyStore"/> — its
    /// membership is derived each frame from
    /// <see cref="EffectiveState.ComputeERS"/> filtered by
    /// <see cref="EffectiveState.IsListedUnfinishedFlight"/>. As a system group it
    /// cannot be hidden (design §7.30) and cannot be a drop target for
    /// manual group assignment (design §7.25). Rename / hide on an
    /// individual member row still works per design §7.33; the group
    /// itself has no X disband button (mirrors the precedent for chain
    /// blocks in <see cref="RecordingsTableUI.DrawChainBlock"/>).
    /// </para>
    ///
    /// <para>
    /// The compute walks ERS once and each rewind point slot once
    /// (<see cref="EffectiveState.RewindSlotClaims"/>). It is still work for the whole career, so a
    /// drawing window computes the list once per draw and hands it down (todo
    /// RECORDINGS-WINDOW-SLOW-REFLY); it is not cached across draws, because membership
    /// reads merge states, terminal states, slots and the ledger, which no one version covers.
    /// </para>
    /// </summary>
    internal static class UnfinishedFlightsGroup
    {
        /// <summary>
        /// Player-facing display name of the virtual group, never saved. It was
        /// "STASH" until the Stash button went (1.0.6).
        /// </summary>
        public const string GroupName = "Unfinished Flights";

        public const string Tooltip =
            "Crashed or falling flights to re-fly from their separation. Only flights that earned nothing after it are listed. Fly takes control at the separation; Seal closes the flight for good.";

        /// <summary>
        /// True iff <paramref name="name"/> equals the virtual group name.
        /// System groups are read-only, cannot be hidden, and reject
        /// drag-into operations (design §5.11 / §7.25 / §7.30).
        /// </summary>
        public static bool IsSystemGroup(string name)
        {
            return !string.IsNullOrEmpty(name)
                && string.Equals(name, GroupName, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Computes the current member list: every recording in ERS that
        /// satisfies <see cref="EffectiveState.IsListedUnfinishedFlight"/>.
        /// Returns a fresh read-only list each call. The underlying ERS
        /// source is cached by <see cref="EffectiveState"/>, so repeated
        /// calls within a frame are cheap.
        /// <para>
        /// Chain dedupe (the one-row-per-logical-flight contract for the
        /// optimizer's phase-change splits) is enforced by
        /// <see cref="EffectiveState.IsUnfinishedFlight(Recording)"/> itself, so every
        /// caller of that predicate — STASH membership here, regular-tree
        /// filtering in <c>RecordingsTableUI</c>, timeline separation
        /// markers, the legacy R-button suppression, and the group-picker
        /// drop-target gate — collapses to the same chain head.
        /// </para>
        /// </summary>
        public static IReadOnlyList<Recording> ComputeMembers()
            => ComputeMembers(new EffectiveState.RewindSlotClaims());

        /// <summary><see cref="ComputeMembers()"/> at the start of a pass whose rows ask the
        /// same questions again: <paramref name="claims"/> then holds the answers.</summary>
        internal static IReadOnlyList<Recording> ComputeMembers(EffectiveState.RewindSlotClaims claims)
        {
            var ers = EffectiveState.ComputeERS();
            var members = new List<Recording>();
            if (ers == null)
            {
                LogRecompute(0);
                return members;
            }

            for (int i = 0; i < ers.Count; i++)
            {
                var rec = ers[i];
                if (rec == null) continue;
                if (EffectiveState.IsListedUnfinishedFlight(rec, claims))
                    members.Add(rec);
            }

            claims.LogFirstSeenSummary();
            LogRecompute(members.Count);
            return members;
        }

        // Verbose-rate-limited recompute summary per design §10.5:
        //   [UnfinishedFlights] recompute: N entries
        // Rate-limited with shared key "unfinishedflights-recompute" so
        // per-frame UI draw does not spam the log.
        private static void LogRecompute(int count)
        {
            ParsekLog.VerboseRateLimited(
                "UnfinishedFlights",
                "unfinishedflights-recompute",
                $"recompute: {count} entries");
        }
    }
}
