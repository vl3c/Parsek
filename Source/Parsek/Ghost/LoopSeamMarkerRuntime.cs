using System;
using System.Collections.Generic;

namespace Parsek
{
    // Design authority: docs/dev/design-dock-event-graph.md 7.3 (emission: once per marker per unit
    // cycle), 10 edge cases 16 / 19, 14 (per member per frame = one double comparison, zero
    // allocations).
    //
    // The RUNTIME half of the loop seam markers: the per-member cursor + dedup the flight engine
    // drives. It lives here, outside the engine, so the rules are headlessly testable.
    //
    // PURITY CONTRACT (mirroring LoopSeamMarkerBuilder.cs): no Unity types, no store reads. The
    // marker lists arrive as PARAMETERS; the source-text gate in DockEventGraphTests
    // pins that, and the gate is a LITERAL scan, so RecordingStore / ParsekScenario / EffectiveState /
    // MissionStore may never be written with a trailing dot here, even in a comment.

    /// <summary>
    /// Per-unit-member seam-marker state: where the sorted-cursor walk has reached, which (marker,
    /// cycle) pairs already fired, and WHICH MARKER LIST that state belongs to.
    ///
    /// <para><b>The marker-list identity check is the load-bearing part.</b> A signature-gated
    /// loop-unit rebuild (toggling a partner-journey link or an interval checkbox mid-flight,
    /// committing a recording) swaps the unit's marker list for a different one WITHOUT a loop-cycle
    /// change. Carrying the old cursor and dedup across that swap silently loses markers: stale fired
    /// keys suppress whatever marker now sits at that index, an advanced cursor skips earlier new
    /// markers, and after a commit the committed-index space itself moved, so the member index no
    /// longer means the same recording. Resetting on a list-reference change makes every rebuild path
    /// correct regardless of where the swap came from; <see cref="Reset"/> (called by the engine when
    /// the whole unit set is replaced) is the belt to that suspenders.</para>
    /// </summary>
    internal sealed class LoopSeamMarkerRuntime
    {
        private sealed class MemberState
        {
            internal int Cursor;
            internal long Cycle = long.MinValue;
            internal object MarkerListIdentity;
            internal readonly HashSet<long> FiredKeys = new HashSet<long>();
        }

        private readonly Dictionary<int, MemberState> byMember = new Dictionary<int, MemberState>();

        /// <summary>Tracked members - a test/diagnostic surface, not consumed by behavior.</summary>
        internal int TrackedMemberCount => byMember.Count;

        /// <summary>
        /// Drops every member's cursor and dedup. Called when the engine is handed a DIFFERENT loop
        /// unit set (a rebuild) and on full ghost teardown, so no state outlives the index space it
        /// was keyed in.
        /// </summary>
        internal void Reset() => byMember.Clear();

        /// <summary>
        /// The per-frame check for one member. Returns the index into <paramref name="markers"/> of
        /// the marker to emit now (already recorded as fired), or -1.
        ///
        /// <para><paramref name="skippedUnfired"/> counts markers for THIS member whose whole window
        /// the clock stepped over without ever firing - the deliberate no-fire behavior at high time
        /// warp (a single frame can advance the loop clock past the entire display window). The
        /// caller logs it: a silent path must still leave evidence.
        /// <paramref name="firstSkippedIndex"/> names one of them for that line, or -1.</para>
        ///
        /// <para>Zero allocations on the steady-state path (dictionary lookup + the pure cursor's
        /// single double comparison); allocation happens once per member on first use.</para>
        /// </summary>
        internal int TryTake(
            IReadOnlyList<GhostPlaybackLogic.LoopSeamMarker> markers,
            int memberIndex,
            double spanLoopUT,
            long unitCycle,
            out int skippedUnfired,
            out int firstSkippedIndex)
        {
            skippedUnfired = 0;
            firstSkippedIndex = -1;
            if (markers == null || markers.Count == 0)
                return -1;

            if (!byMember.TryGetValue(memberIndex, out MemberState st))
            {
                st = new MemberState();
                byMember[memberIndex] = st;
            }
            // A new cycle replays the whole span, so every marker is due again; a new marker LIST is
            // a different unit entirely and its state must not inherit anything.
            if (st.Cycle != unitCycle || !ReferenceEquals(st.MarkerListIdentity, markers))
            {
                st.Cycle = unitCycle;
                st.MarkerListIdentity = markers;
                st.Cursor = 0;
                st.FiredKeys.Clear();
            }

            int index = GhostPlaybackLogic.TryResolveSeamMarkerToEmit(
                markers, memberIndex, spanLoopUT, ref st.Cursor, st.FiredKeys, unitCycle,
                out skippedUnfired, out firstSkippedIndex);
            if (index >= 0)
                st.FiredKeys.Add(GhostPlaybackLogic.SeamMarkerDedupKey(index, unitCycle));
            return index;
        }
    }
}
