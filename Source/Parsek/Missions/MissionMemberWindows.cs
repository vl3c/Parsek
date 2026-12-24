using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which recordings a mission's interval selection plays, over what windows, and where their
    /// timing span ends. The loop unit builder, the Missions window and a route's stop render read
    /// it here; it depends on no builder, so a caller can ask for the span without the unit. Pure.
    /// </summary>
    internal static class MissionMemberWindows
    {
        /// <summary>
        /// Maps a Mission's interval-level selection (<see cref="Mission.ExcludedIntervalKeys"/>) to
        /// its committed loop members + their TRIMMED render windows, keyed by committed index. This
        /// is the single source of truth for "which recordings does this looped mission include, and
        /// over what time window" - <see cref="MissionLoopUnitBuilder.TryBuildMissionUnit"/> builds the actual span clock
        /// from it, and the Missions UI (period-cell effective-cadence display + watch target) reads
        /// it so the displayed cadence and watch candidates match the looped reality exactly (rather
        /// than the legacy through-line-head selection, which ignored interval trims).
        ///
        /// Each included vessel's render window (from <see cref="MissionIntervalSelection.ComputeRenderWindows"/>)
        /// is intersected with each member recording's own [StartUT, EndUT]; a member entirely
        /// outside the window is dropped, and the first claimant wins on duplicate RecordingIds.
        /// <paramref name="indexById"/> is the committed RecordingId -> index map (pass the shared one
        /// from <see cref="MissionLoopUnitBuilder.Build"/>, or null to build it here). Empty exclusions => every window spans
        /// the whole vessel, so each member keeps its full range. A positive
        /// <paramref name="spanStartFloorUT"/> (a mining-site route's start,
        /// <see cref="Mission.SpanStartFloorUT"/>) also clips every window to start at or after
        /// it, dropping a member that ends at or before it; -1 clips nothing. The recordings of
        /// <paramref name="hiddenRecordingIds"/> (<see cref="Mission.RouteHiddenRecordingIds"/>)
        /// are never members: a hole in their vessel's window, which leaves the vessel's other
        /// recordings and their windows as they are. Pure: no Unity, no shared state.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> ComputeTrimmedMemberWindows(
            MissionThroughLineView view,
            List<MissionCompositionNode> compRoots,
            IReadOnlyList<Recording> committed,
            ICollection<string> excludedIntervalKeys,
            Dictionary<string, int> indexById,
            out int vesselWindowCount,
            out int skippedNotCommitted,
            double spanStartFloorUT = -1.0,
            ICollection<string> hiddenRecordingIds = null)
        {
            var memberWindowByIndex = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            vesselWindowCount = 0;
            skippedNotCommitted = 0;
            if (view == null || compRoots == null || committed == null)
                return memberWindowByIndex;
            if (indexById == null)
                indexById = BuildIndexById(committed);

            Dictionary<string, MissionIntervalSelection.RenderWindow> vesselWindows =
                MissionIntervalSelection.ComputeRenderWindows(compRoots, excludedIntervalKeys);
            vesselWindowCount = vesselWindows.Count;
            foreach (var vw in vesselWindows)
            {
                if (!view.ByHeadId.TryGetValue(vw.Key, out MissionThroughLine tl))
                    continue;
                double winStart = vw.Value.StartUT;
                double winEnd = vw.Value.EndUT;
                var members = tl.MemberLegIds;
                for (int i = 0; i < members.Count; i++)
                {
                    string id = members[i];
                    if (string.IsNullOrEmpty(id)
                        || (hiddenRecordingIds != null && hiddenRecordingIds.Contains(id)))
                        continue;
                    if (!indexById.TryGetValue(id, out int idx))
                    {
                        skippedNotCommitted++;
                        continue;
                    }
                    if (memberWindowByIndex.ContainsKey(idx))
                        continue; // first wins on duplicate ids
                    Recording rec = committed[idx];
                    double rStart = Math.Max(winStart, rec.StartUT);
                    if (spanStartFloorUT > 0.0)
                        rStart = Math.Max(rStart, spanStartFloorUT);
                    double rEnd = Math.Min(winEnd, rec.EndUT);
                    if (rEnd <= rStart)
                        continue; // member entirely outside the vessel's render window (trimmed off)
                    memberWindowByIndex[idx] =
                        new GhostPlaybackLogic.LoopUnit.MemberWindow(rStart, rEnd);
                }
            }
            return memberWindowByIndex;
        }

        /// <summary>
        /// A member's TIMING end: its drawn window's end, or its last recorded UT when the window
        /// reaches into a predicted tail (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/>). NaN when the window holds no
        /// recorded time at all. Pure.
        /// </summary>
        internal static double MemberTimingEndUT(
            GhostPlaybackLogic.LoopUnit.MemberWindow window, Recording rec)
        {
            double recordedEndUT = rec != null ? PredictedEndingTakeover.ResolveRecordedEndUT(rec) : window.EndUT;
            if (!(recordedEndUT > window.StartUT))
                return double.NaN;
            return Math.Min(window.EndUT, recordedEndUT);
        }

        /// <summary>
        /// The timing span's end: the latest <see cref="MemberTimingEndUT"/> over the members, so a
        /// predicted fall counts toward no loop timing (owner ruling 2026-11-24). Falls back to the
        /// drawn end when no member holds recorded time. <paramref name="fallMembers"/> = the members
        /// drawn past it. Shared by the unit builder and the Missions period cell. Pure.
        /// </summary>
        internal static double ComputeTimingSpanEndUT(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, out int fallMembers)
        {
            fallMembers = 0;
            double timingEndUT = double.NegativeInfinity;
            double drawnEndUT = double.NegativeInfinity;
            foreach (var kv in memberWindows)
            {
                Recording rec = committed != null && kv.Key >= 0 && kv.Key < committed.Count
                    ? committed[kv.Key] : null;
                double memberEndUT = MemberTimingEndUT(kv.Value, rec);
                if (memberEndUT > timingEndUT) timingEndUT = memberEndUT;
                if (kv.Value.EndUT > drawnEndUT) drawnEndUT = kv.Value.EndUT;
            }
            if (double.IsNegativeInfinity(timingEndUT))
                return drawnEndUT;
            foreach (var kv in memberWindows)
                if (kv.Value.EndUT > timingEndUT + LoopTiming.BoundaryEpsilon)
                    fallMembers++;
            return timingEndUT;
        }

        /// <summary>
        /// The member windows the periodicity constraints read: each clipped to its recorded part, a
        /// member with none dropped. Returns <paramref name="windows"/> itself when nothing is
        /// clipped. Pure.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> ComputeTimingMemberWindows(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed)
        {
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> clipped = null;
            foreach (var kv in windows)
            {
                double endUT = MemberTimingEndUT(kv.Value, committed[kv.Key]);
                if (endUT == kv.Value.EndUT)
                    continue;
                if (clipped == null)
                    clipped = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(windows);
                if (double.IsNaN(endUT))
                    clipped.Remove(kv.Key);
                else
                    clipped[kv.Key] = new GhostPlaybackLogic.LoopUnit.MemberWindow(kv.Value.StartUT, endUT);
            }
            return clipped == null || clipped.Count == 0 ? windows : clipped;
        }

        /// <summary>The committed RecordingId -&gt; index map; the first index wins on duplicate ids. Pure.</summary>
        internal static Dictionary<string, int> BuildIndexById(IReadOnlyList<Recording> committed)
        {
            var indexById = new Dictionary<string, int>();
            if (committed == null)
                return indexById;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                if (!indexById.ContainsKey(rec.RecordingId))
                    indexById[rec.RecordingId] = i; // first wins on duplicate ids
            }
            return indexById;
        }
    }
}
