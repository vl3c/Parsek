using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What a row's player settings refused at an optimization pass. Stored on the row as
    /// <see cref="Recording.SettingsHold"/>; a set bit keeps its refusal when the setting is undone.
    /// </summary>
    [Flags]
    internal enum SettingsHoldKind
    {
        None = 0,
        /// <summary>A loop, a loop range, ghost off, hide, a loop interval or a loop anchor
        /// refused a merge with a chain neighbour (<see cref="RecordingOptimizer.CanAutoMerge"/>).</summary>
        Merge = 1,
        /// <summary>A loop or a loop range refused the boring-tail trim.</summary>
        Trim = 2,
        /// <summary>A loop range refused a split.</summary>
        Split = 4,
    }

    /// <summary>
    /// The settings hold of split rules 1 to 3 (todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 5). A
    /// committed row is organized at its commit and later flying only appends (owner statement
    /// 2026-12-03, docs/parsek-flight-recorder-design.md 14.1). Every row of split rules 1 to 3
    /// was committed by an older build whose commit pass organized it; a player setting set
    /// afterwards (a loop, hide, ghost off) refuses the merge, trim or split the pass would
    /// otherwise make, and undoing the setting used to lift that refusal, so the next pass
    /// re-organized the row. The pass now records each refusal on the row when it sees it
    /// (<see cref="StampSettingsHolds"/>), and the record outlives the setting. At the pass that
    /// stamps it the hold refuses exactly what the settings refuse, so no row loads differently;
    /// only a later undo of the setting behaves differently. Version-4 rows never need it (an
    /// organized row is never merged, cut or trimmed again), nor does a row newer than the build
    /// (held verbatim).
    /// </summary>
    internal static partial class RecordingOptimizer
    {
        /// <summary>True for a row the settings hold applies to: split rules 1 to 3 (key absent
        /// reads as 1), not a row stamped by a newer build.</summary>
        internal static bool SettingsHoldApplies(Recording rec)
            => rec != null
               && !IsSplitRuleVersionNewerThanBuild(rec)
               && EffectiveSplitRuleVersion(rec) < SplitRuleVersionManeuverCuts;

        /// <summary>
        /// Pure: what <paramref name="rec"/>'s player settings refuse now. Merge: the user-intent
        /// checks of <see cref="CanAutoMerge"/> (loop, loop range, ghost off, hide, a loop
        /// interval other than the untouched sentinel, a loop anchor). Trim: the loop-settings skip
        /// of <see cref="TrimBoringTailInternal"/>. Split: the loop-range skip of
        /// <see cref="FindSplitCandidatesForOptimizer"/>.
        /// </summary>
        internal static SettingsHoldKind SettingsRefusalsNow(Recording rec)
        {
            if (rec == null) return SettingsHoldKind.None;
            bool range = HasPlayerLoopRange(rec);
            var kinds = SettingsHoldKind.None;
            if (rec.LoopPlayback || range || !rec.PlaybackEnabled || rec.Hidden
                || rec.LoopIntervalSeconds != LoopTiming.UntouchedLoopIntervalSentinel
                || rec.LoopAnchorVesselId != 0)
                kinds |= SettingsHoldKind.Merge;
            if (rec.LoopPlayback || range)
                kinds |= SettingsHoldKind.Trim;
            if (range)
                kinds |= SettingsHoldKind.Split;
            return kinds;
        }

        /// <summary>True when <paramref name="rec"/> carries a settings hold of
        /// <paramref name="kind"/>.</summary>
        internal static bool HoldsSettings(Recording rec, SettingsHoldKind kind)
            => rec != null && (rec.SettingsHold & (int)kind) != 0;

        /// <summary>
        /// The first step of an optimization pass: on every committed row the hold applies to
        /// (<see cref="SettingsHoldApplies"/>) and <paramref name="skip"/> does not name (a route
        /// source, a tree held by a live copy, a row a live Re-Fly owns, a NotCommitted attempt, a
        /// superseded row: the pass leaves those alone for other reasons, and a Re-Fly attempt's
        /// ghost-off is the session's own, not the player's), the refusals its settings make now
        /// are added to <see cref="Recording.SettingsHold"/>. Never clears a bit. Returns how many
        /// rows gained a bit; one Info summary when any did (at most 20 Verbose per-row lines).
        /// </summary>
        internal static int StampSettingsHolds(IReadOnlyList<Recording> recordings, Func<Recording, bool> skip)
        {
            if (recordings == null) return 0;
            int stamped = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (!SettingsHoldApplies(rec) || (skip != null && skip(rec))) continue;
                int now = (int)SettingsRefusalsNow(rec);
                int added = now & ~rec.SettingsHold;
                if (added == 0) continue;
                rec.SettingsHold |= added;
                if (stamped < 20)
                    ParsekLog.Verbose("RecordingStore",
                        $"Settings hold: '{rec.RecordingId}' v{EffectiveSplitRuleVersion(rec).ToString(CultureInfo.InvariantCulture)} " +
                        $"now holds {(SettingsHoldKind)rec.SettingsHold} (added {(SettingsHoldKind)added}) - undoing the setting " +
                        "will not re-organize the row");
                stamped++;
            }
            if (stamped > 0)
                ParsekLog.Info("RecordingStore",
                    $"Optimization pass: settings hold recorded on {stamped.ToString(CultureInfo.InvariantCulture)} " +
                    "row(s) of split rules 1 to 3 (a player setting refuses their merge, trim or split)");
            return stamped;
        }
    }
}
