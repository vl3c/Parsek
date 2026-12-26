using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One vessel line of the rewatched mission as the next-ship pick reads it
    /// (docs/dev/design-mission-rewatch.md 14): the recordings it flies and the end of its
    /// original pass (a loop repeat after it is not this line flying).
    /// </summary>
    internal sealed class RewatchMemberLine
    {
        internal string LineId;
        internal string Name;
        internal double StartUT = double.NaN;
        internal double EndUT = double.NaN;
        internal bool IsPerson;
        internal readonly List<string> RecordingIds = new List<string>();
        /// <summary>The drawn line this one separated from (the separation lineage), or null.</summary>
        internal string ParentLineId;
        /// <summary>The line's recordings with their spans (a bridged line's included), for the jump's follow.</summary>
        internal readonly List<RewatchMemberPiece> Pieces = new List<RewatchMemberPiece>();
        /// <summary>
        /// The member line this one's vessel joins at its end (its last piece docks with it or its
        /// kerbal boards it), or null; the jump's follow rides that join (design 13.9).
        /// </summary>
        internal string MergesIntoLineId;
        /// <summary>The UT of that join (the last piece's end), NaN when none.</summary>
        internal double MergeUT = double.NaN;
    }

    /// <summary>What one Profile row's jump cell shows during a rewatch of its mission.</summary>
    internal enum RewatchJumpRowState
    {
        /// <summary>The row is no moment (a Summary row, the End row, a clipped span): no cell.</summary>
        None,
        /// <summary>Ahead of the clock: the `&gt;` button, a press warps there.</summary>
        Ahead,
        /// <summary>Behind the clock: a greyed `&gt;`, "Already passed".</summary>
        Passed,
        /// <summary>The row the mission is at now: a greyed `&gt;`, the element drawn in green.</summary>
        Current,
        /// <summary>The running jump's target: the `x` button, a press stops the warp.</summary>
        Target,
        /// <summary>The rewatch is entering or ending: a greyed `&gt;`, "Not available now".</summary>
        NotNow,
    }

    /// <summary>A jump to one moment of the rewatched mission (a Profile row, or a plain UT from the seam).</summary>
    internal struct RewatchJumpRequest
    {
        /// <summary>The Profile row's key, or null for a plain UT.</summary>
        internal string RowKey;
        /// <summary>The row's element text ("Descent"), or a UT label.</summary>
        internal string Label;
        /// <summary>The body the moment is at (the row's location), or null.</summary>
        internal string Body;
        /// <summary>The row's vessel line (the jump's follow watches its ghost), or null for a plain UT.</summary>
        internal string LineId;
        /// <summary>The moment's own UT.</summary>
        internal double RowUT;
        /// <summary>Where the warp stops: <see cref="RowUT"/> minus the lead.</summary>
        internal double TargetUT;
        internal double LeadSeconds;
        /// <summary>Who asked: <c>profile</c> (the window's button) or <c>seam</c>.</summary>
        internal string Source;
    }

    /// <summary>The live facts the Profile window draws its jump cells from.</summary>
    internal struct RewatchJumpFacts
    {
        /// <summary>The visit is in its flight and rewatches this tree (Entering, Watching, Ending).</summary>
        internal bool InVisit;
        /// <summary>The session is Watching: a jump can start.</summary>
        internal bool Watching;
        internal double NowUT;
        /// <summary>The running jump's row key, or null.</summary>
        internal string TargetRowKey;
        internal bool Running;
        /// <summary>The recording the far watch follows, or null.</summary>
        internal string WatchedRecordingId;
    }

    /// <summary>
    /// The jump's row rules (docs/dev/design-mission-rewatch.md 13), pure over the Profile's rows:
    /// which rows are moments, where a jump to one stops, what its cell shows, the phase the
    /// mission is in now, and the seam's <c>to=next</c> / <c>to=last</c> picks. Module Missions, so
    /// the Profile window reads them without reaching the session.
    /// </summary>
    internal static class RewatchJumpRows
    {
        /// <summary>A jump arrives this long before an ordinary moment (owner 2026-12-19: 5 s, down from 10 s).</summary>
        internal const double LeadSeconds = 5.0;
        /// <summary>A touchdown, splashdown or dock arrives this long before (the approach is the show).</summary>
        internal const double ArrivalLeadSeconds = 30.0;
        /// <summary>A target closer than this to the clock is no jump: the row reads Already passed.</summary>
        internal const double MinAheadSeconds = 2.0;

        internal const string CellAheadLabel = ">>>";
        // "1x", not a bare "x": pressing it drops the warp to 1x (owner, 2026-12-10).
        internal const string CellTargetLabel = "1x";
        internal const string AheadTooltip = "Warp to this moment (arrives 5 s before it)";
        internal const string AheadArrivalTooltip = "Warp to this moment (arrives 30 s before it)";
        internal const string TargetTooltip = "Warping here now. Press to stop the warp";
        internal const string PassedTooltip = "Already passed. Time only moves forward in a rewatch";
        internal const string CurrentTooltip = "The mission is at this moment now";
        internal const string NotNowTooltip = "Not available now";

        /// <summary>
        /// A row a jump can go to: a vessel line, phase or event with a finite UT, not the End row
        /// (the rewatch ends there), not a span the include set clipped, not an instant after its
        /// line's end, not another mission's dock.
        /// </summary>
        internal static bool IsMoment(MissionProfileRow row)
        {
            if (row == null || double.IsNaN(row.UT) || double.IsInfinity(row.UT))
                return false;
            if (row.Kind != MissionProfileRowKind.Line && row.Kind != MissionProfileRowKind.Phase
                && row.Kind != MissionProfileRowKind.Event)
                return false;
            if (row.EventKind == ProfileEventKind.End)
                return false;
            return !row.IsClipped && !row.IsAfterLineEnd && !row.IsOtherMission;
        }

        /// <summary>An arrival: a surface stay or docked phase, a touchdown, splashdown or dock event.</summary>
        internal static bool IsArrival(MissionProfileRow row)
        {
            if (row == null)
                return false;
            if (row.Kind == MissionProfileRowKind.Phase)
                return row.PhaseKind == ProfilePhaseKind.SurfaceStay || row.PhaseKind == ProfilePhaseKind.Docked;
            if (row.Kind == MissionProfileRowKind.Event)
                return row.EventKind == ProfileEventKind.Touchdown || row.EventKind == ProfileEventKind.Splashdown
                    || row.EventKind == ProfileEventKind.Docking;
            return false;
        }

        internal static double LeadFor(MissionProfileRow row) => IsArrival(row) ? ArrivalLeadSeconds : LeadSeconds;

        /// <summary>Where a jump to the row stops: its UT minus its lead.</summary>
        internal static double TargetUTFor(MissionProfileRow row)
            => row == null ? double.NaN : row.UT - LeadFor(row);

        /// <summary>The target is a forward move: more than <see cref="MinAheadSeconds"/> past the clock.</summary>
        internal static bool IsAhead(double targetUT, double nowUT)
            => !double.IsNaN(targetUT) && !double.IsNaN(nowUT) && targetUT > nowUT + MinAheadSeconds;

        /// <summary>
        /// The row's cell (design 13): no cell for a row that is no moment; NotNow outside
        /// Watching; Target for the running jump's row; Ahead / Current / Passed by the clock.
        /// </summary>
        internal static RewatchJumpRowState DecideRowState(MissionProfileRow row, RewatchJumpFacts facts,
            string currentRowKey)
        {
            if (!IsMoment(row))
                return RewatchJumpRowState.None;
            if (!facts.Watching)
                return RewatchJumpRowState.NotNow;
            if (facts.Running && !string.IsNullOrEmpty(facts.TargetRowKey)
                && string.Equals(facts.TargetRowKey, row.Key, StringComparison.Ordinal))
                return RewatchJumpRowState.Target;
            if (IsAhead(TargetUTFor(row), facts.NowUT))
                return RewatchJumpRowState.Ahead;
            if (!string.IsNullOrEmpty(currentRowKey) && string.Equals(currentRowKey, row.Key, StringComparison.Ordinal))
                return RewatchJumpRowState.Current;
            return RewatchJumpRowState.Passed;
        }

        /// <summary>The cell's hover for a state (null for None).</summary>
        internal static string TooltipFor(RewatchJumpRowState state, MissionProfileRow row)
        {
            switch (state)
            {
                case RewatchJumpRowState.Ahead: return IsArrival(row) ? AheadArrivalTooltip : AheadTooltip;
                case RewatchJumpRowState.Target: return TargetTooltip;
                case RewatchJumpRowState.Passed: return PassedTooltip;
                case RewatchJumpRowState.Current: return CurrentTooltip;
                case RewatchJumpRowState.NotNow: return NotNowTooltip;
                default: return null;
            }
        }

        /// <summary>The line the watched recording flies on: the line whose pieces hold it, else the first drawn line.</summary>
        internal static string ResolveWatchedLineId(MissionProfile profile, string watchedRecordingId)
        {
            if (profile == null)
                return null;
            string first = null;
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                MissionProfileLine line = profile.Lines[i];
                if (line == null)
                    continue;
                if (first == null && line.IsDrawn)
                    first = line.LineId;
                string found = FindLineHolding(line, watchedRecordingId);
                if (found != null)
                    return found;
            }
            return first;
        }

        /// <summary>
        /// The line whose rows carry the green current mark: the drawn line of the vessel the
        /// camera watches, and only that one (owner 2026-12-13: "the on-screen watched entry, not
        /// some other simultaneous entry"). A Re-Fly bridge's line is drawn as the line it was
        /// carried into, so it marks that one. Unlike <see cref="ResolveWatchedLineId"/> there is
        /// no first-line fallback: an unknown recording, or a line the Profile does not draw (a
        /// collapsed EVA, a partner), marks nothing rather than another vessel. Pure.
        /// </summary>
        internal static string ResolveMarkedLineId(MissionProfile profile, string watchedRecordingId)
        {
            if (profile == null || string.IsNullOrEmpty(watchedRecordingId))
                return null;
            var all = new List<MissionProfileLine>();
            AddDepthFirst(all, profile.Lines);
            MissionProfileLine holder = null;
            var byId = new Dictionary<string, MissionProfileLine>(StringComparer.Ordinal);
            foreach (MissionProfileLine l in all)
            {
                if (l == null)
                    continue;
                if (!string.IsNullOrEmpty(l.LineId) && !byId.ContainsKey(l.LineId))
                    byId[l.LineId] = l;
                if (holder == null && OwnsPiece(l, watchedRecordingId))
                    holder = l;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (holder != null && holder.MergedIntoLineId != null && seen.Add(holder.LineId ?? ""))
                byId.TryGetValue(holder.MergedIntoLineId, out holder);
            return holder != null && holder.IsDrawn ? holder.LineId : null;
        }

        private static bool OwnsPiece(MissionProfileLine line, string recordingId)
        {
            for (int p = 0; p < line.Pieces.Count; p++)
                if (line.Pieces[p] != null && string.Equals(line.Pieces[p].RecordingId, recordingId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>The <c>why</c> of a line whose last piece ends in an explosion (design 14).</summary>
        internal const string WhyEndsDestroyedAfterExplosion = "ends-destroyed-after-explosion";

        /// <summary>
        /// A line's last piece plays the explosion at its end: Destroyed, not a quiet end (stock
        /// deleted it under its chutes, owner ruling Q14, or a mod removed it whole) and not a linked old tip (split rule v4
        /// 5.4: its kept Destroyed is a chain seam). The same three facts
        /// <c>GhostPlaybackEngine.TriggerExplosionIfDestroyed</c> reads, from the recording.
        /// </summary>
        internal static bool EndPlaysExplosion(Recording last, bool lastIsLinkedOldTip)
        {
            return last != null && last.TerminalStateValue == TerminalState.Destroyed
                && !RemovedPieceEnding.IsQuietDestroyedEnd(last) && !lastIsLinkedOldTip;
        }

        /// <summary>
        /// The end UT of the line the watched recording flies on (design-mission-rewatch.md 11.21:
        /// the end countdown starts 5 s before it). The line is <see cref="ResolveWatchedLineId"/>'s,
        /// taken only when it holds the recording itself (its first-drawn fallback would name
        /// another vessel's end) and is drawn. NaN, with <paramref name="why"/> naming the reason,
        /// when no such line exists, when the line ends Docked, Boarded or with no ending (the
        /// vessel goes on as another line's, or is still flying: the far watch's own end starts
        /// the countdown then, as before), when the watched recording itself ends Boarded or
        /// Docked (the watch follows the vessel it went into at once, design 14.1 rule 6), or when its end UT is not finite. The crash rule
        /// (owner item 1, 2026-12-10; design 14): a line whose last piece ends in an
        /// explosion (<see cref="EndPlaysExplosion"/>) returns NaN with
        /// <see cref="WhyEndsDestroyedAfterExplosion"/>, so no countdown starts before the
        /// explosion, and its end UT in <paramref name="explosionUT"/> (NaN otherwise), so the
        /// approach still brings the clock there at 1x. <paramref name="isLinkedOldTip"/> null
        /// reads no recording as a linked old tip.
        /// </summary>
        internal static double WatchedLineEndUT(MissionProfile profile, string watchedRecordingId,
            Func<Recording, bool> isLinkedOldTip, out string lineId, out string why, out double explosionUT)
        {
            explosionUT = double.NaN;
            lineId = null;
            if (profile == null)
            {
                why = "no-profile";
                return double.NaN;
            }
            if (string.IsNullOrEmpty(watchedRecordingId))
            {
                why = "no-watched-recording";
                return double.NaN;
            }
            string resolved = ResolveWatchedLineId(profile, watchedRecordingId);
            MissionProfileLine line = FindLineById(profile.Lines, resolved);
            if (line == null || !HoldsOwn(line, watchedRecordingId))
            {
                why = "watched-not-on-a-line";
                return double.NaN;
            }
            lineId = line.LineId;
            if (!line.IsDrawn)
            {
                why = "line-not-drawn";
                return double.NaN;
            }
            Recording last = line.Pieces.Count > 0 ? line.Pieces[line.Pieces.Count - 1] : null;
            TerminalState? terminal = last != null ? last.TerminalStateValue : null;
            if (!terminal.HasValue)
            {
                why = "line-end-open";
                return double.NaN;
            }
            if (terminal.Value == TerminalState.Docked || terminal.Value == TerminalState.Boarded)
            {
                why = "line-ends-" + terminal.Value.ToString().ToLowerInvariant();
                return double.NaN;
            }
            // The watched piece itself ends Boarded or Docked: the watch follows the vessel it
            // went into at once (design 14.1 rule 6), so this line's end is not the watch's end.
            // The boarded vessel's piece stays on the person's line as its last piece when the
            // kerbal's run reached it before the vessel's own run did (the Missions row's rule).
            TerminalState? own = OwnPieceTerminal(line, watchedRecordingId);
            if (own == TerminalState.Docked || own == TerminalState.Boarded)
            {
                why = "watched-ends-" + own.Value.ToString().ToLowerInvariant();
                return double.NaN;
            }
            if (double.IsNaN(line.EndUT) || double.IsInfinity(line.EndUT))
            {
                why = "no-end-ut";
                return double.NaN;
            }
            if (EndPlaysExplosion(last, isLinkedOldTip != null && isLinkedOldTip(last)))
            {
                why = WhyEndsDestroyedAfterExplosion;
                explosionUT = line.EndUT;
                return double.NaN;
            }
            why = "ends-" + terminal.Value.ToString().ToLowerInvariant();
            return line.EndUT;
        }

        /// <summary>
        /// Every vessel line of the rewatched mission the next-ship pick can read (design 14):
        /// each drawn line, with its own pieces and the pieces of every line bridged into it
        /// (a Re-Fly bridge's <c>MergedIntoLineId</c>), and its start and end UT, the end of
        /// its original pass. Hidden, partner and collapsed lines are left out. Pure.
        /// </summary>
        internal static List<RewatchMemberLine> CollectMemberLines(MissionProfile profile)
        {
            var result = new List<RewatchMemberLine>();
            if (profile == null)
                return result;
            var byId = new Dictionary<string, RewatchMemberLine>(StringComparer.Ordinal);
            var all = new List<MissionProfileLine>();
            AddDepthFirst(all, profile.Lines);
            foreach (MissionProfileLine l in all)
            {
                if (l == null || !l.IsDrawn || string.IsNullOrEmpty(l.LineId) || byId.ContainsKey(l.LineId))
                    continue;
                var m = new RewatchMemberLine
                {
                    LineId = l.LineId, Name = l.Name, StartUT = l.StartUT, EndUT = l.EndUT, IsPerson = l.IsPerson,
                };
                AddPieceIds(m, l);
                byId[l.LineId] = m;
                result.Add(m);
            }
            foreach (MissionProfileLine l in all)
            {
                RewatchMemberLine into;
                if (l == null || l.MergedIntoLineId == null || !byId.TryGetValue(l.MergedIntoLineId, out into))
                    continue;
                AddPieceIds(into, l);
            }
            var allById = new Dictionary<string, MissionProfileLine>(StringComparer.Ordinal);
            foreach (MissionProfileLine l in all)
                if (l != null && !string.IsNullOrEmpty(l.LineId) && !allById.ContainsKey(l.LineId))
                    allById[l.LineId] = l;
            foreach (RewatchMemberLine m in result)
            {
                MissionProfileLine own;
                if (allById.TryGetValue(m.LineId, out own))
                    m.ParentLineId = ResolveDrawnParent(own.ParentLineId, allById, byId);
            }
            ResolveMerges(all, byId);
            return result;
        }

        // The member line a profile line's pieces belong to: itself when drawn, the line a Re-Fly
        // bridge carried it into, else none.
        private static string MemberLineOf(MissionProfileLine l, Dictionary<string, RewatchMemberLine> byId)
        {
            if (l == null)
                return null;
            if (!string.IsNullOrEmpty(l.LineId) && l.IsDrawn && byId.ContainsKey(l.LineId))
                return l.LineId;
            if (l.MergedIntoLineId != null && byId.ContainsKey(l.MergedIntoLineId))
                return l.MergedIntoLineId;
            return null;
        }

        // A member line that docks with, or whose kerbal boards, another member line joins it:
        // a piece of the line ending Docked or Boarded whose branch point starts a piece of another
        // member line (the merged vessel's next recording) sets MergesIntoLineId and MergeUT. The
        // merged vessel's piece sits on the line whose run reached it first, either parent's, and
        // the line's own pieces can run on after the join, so no piece's place in the line
        // decides it; a line with several joins keeps its latest. A join into its own line only
        // is no join, and neither is the dock's other parent, whose vessel the merged one
        // continues (same launch identity: the ship a lander docks to, the lander a kerbal boards).
        private static void ResolveMerges(List<MissionProfileLine> all, Dictionary<string, RewatchMemberLine> byId)
        {
            var startedBy = new Dictionary<string, List<KeyValuePair<string, Recording>>>(StringComparer.Ordinal);
            var joins = new List<KeyValuePair<string, Recording>>();
            foreach (MissionProfileLine l in all)
            {
                string member = MemberLineOf(l, byId);
                if (member == null)
                    continue;
                for (int p = 0; p < l.Pieces.Count; p++)
                {
                    Recording r = l.Pieces[p];
                    if (r == null)
                        continue;
                    if (!string.IsNullOrEmpty(r.ParentBranchPointId))
                    {
                        List<KeyValuePair<string, Recording>> lines;
                        if (!startedBy.TryGetValue(r.ParentBranchPointId, out lines))
                            startedBy[r.ParentBranchPointId] = lines = new List<KeyValuePair<string, Recording>>();
                        lines.Add(new KeyValuePair<string, Recording>(member, r));
                    }
                    if ((r.TerminalStateValue == TerminalState.Docked || r.TerminalStateValue == TerminalState.Boarded)
                        && !string.IsNullOrEmpty(r.ChildBranchPointId))
                        joins.Add(new KeyValuePair<string, Recording>(member, r));
                }
            }
            foreach (KeyValuePair<string, Recording> kv in joins)
            {
                List<KeyValuePair<string, Recording>> lines;
                if (!startedBy.TryGetValue(kv.Value.ChildBranchPointId, out lines))
                    continue;
                string into = null;
                for (int i = 0; i < lines.Count && into == null; i++)
                    if (!string.Equals(lines[i].Key, kv.Key, StringComparison.Ordinal)
                        && !VesselLaunchIdentity.RecordingsShareLaunch(kv.Value, lines[i].Value))
                        into = lines[i].Key;
                if (into == null)
                    continue;
                RewatchMemberLine m = byId[kv.Key];
                if (m.MergesIntoLineId != null && !(kv.Value.EndUT > m.MergeUT))
                    continue;
                m.MergesIntoLineId = into;
                m.MergeUT = kv.Value.EndUT;
            }
        }

        // The drawn member line a parent id stands for: the parent itself when drawn, the line a
        // Re-Fly bridge carried it into, else its own parent, walked up (a partner, collapsed or
        // hidden line is skipped, so the separation lineage stays unbroken).
        private static string ResolveDrawnParent(string parentId, Dictionary<string, MissionProfileLine> allById,
            Dictionary<string, RewatchMemberLine> byId)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (!string.IsNullOrEmpty(parentId) && seen.Add(parentId))
            {
                if (byId.ContainsKey(parentId))
                    return parentId;
                MissionProfileLine p;
                if (!allById.TryGetValue(parentId, out p) || p == null)
                    return null;
                if (p.MergedIntoLineId != null && byId.ContainsKey(p.MergedIntoLineId))
                    return p.MergedIntoLineId;
                parentId = p.ParentLineId;
            }
            return null;
        }

        // Every line depth first, the Profile builder's own order (kept here so this pure
        // reader names no builder).
        private static void AddDepthFirst(List<MissionProfileLine> into, IList<MissionProfileLine> lines)
        {
            for (int i = 0; lines != null && i < lines.Count; i++)
            {
                if (lines[i] == null)
                    continue;
                into.Add(lines[i]);
                AddDepthFirst(into, lines[i].Children);
            }
        }

        private static void AddPieceIds(RewatchMemberLine m, MissionProfileLine l)
        {
            for (int p = 0; p < l.Pieces.Count; p++)
            {
                Recording r = l.Pieces[p];
                string id = r != null ? r.RecordingId : null;
                if (string.IsNullOrEmpty(id) || m.RecordingIds.Contains(id))
                    continue;
                m.RecordingIds.Add(id);
                m.Pieces.Add(new RewatchMemberPiece { RecordingId = id, StartUT = r.StartUT, EndUT = r.EndUT });
            }
        }

        /// <summary>The member line that holds <paramref name="recordingId"/>, or null.</summary>
        internal static RewatchMemberLine FindMemberLine(IList<RewatchMemberLine> lines, string recordingId)
        {
            if (lines == null || string.IsNullOrEmpty(recordingId))
                return null;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != null && lines[i].RecordingIds.Contains(recordingId))
                    return lines[i];
            return null;
        }

        private static MissionProfileLine FindLineById(IList<MissionProfileLine> lines, string lineId)
        {
            if (lines == null || string.IsNullOrEmpty(lineId))
                return null;
            for (int i = 0; i < lines.Count; i++)
            {
                MissionProfileLine l = lines[i];
                if (l == null)
                    continue;
                if (string.Equals(l.LineId, lineId, StringComparison.Ordinal))
                    return l;
                MissionProfileLine found = FindLineById(l.Children, lineId);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static bool HoldsOwn(MissionProfileLine line, string recordingId)
        {
            for (int p = 0; p < line.Pieces.Count; p++)
                if (line.Pieces[p] != null && string.Equals(line.Pieces[p].RecordingId, recordingId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static TerminalState? OwnPieceTerminal(MissionProfileLine line, string recordingId)
        {
            for (int p = 0; p < line.Pieces.Count; p++)
                if (line.Pieces[p] != null && string.Equals(line.Pieces[p].RecordingId, recordingId, StringComparison.Ordinal))
                    return line.Pieces[p].TerminalStateValue;
            return null;
        }

        private static string FindLineHolding(MissionProfileLine line, string recordingId)
        {
            if (line == null || string.IsNullOrEmpty(recordingId))
                return null;
            for (int p = 0; p < line.Pieces.Count; p++)
                if (line.Pieces[p] != null && string.Equals(line.Pieces[p].RecordingId, recordingId, StringComparison.Ordinal))
                    return line.LineId;
            for (int c = 0; c < line.Children.Count; c++)
            {
                string found = FindLineHolding(line.Children[c], recordingId);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// <summary>
        /// The row the mission is at now (design 13, owner 2026-12-13): on the watched line, the
        /// deepest moment whose jump cell is no longer ahead of the clock, so the green mark sits
        /// on the last greyed `&gt;&gt;&gt;` and moves with the cells, down to a sub-phase, an
        /// event or a single burn. The latest row UT wins; a tie goes to the row later in table
        /// order (the deeper one: a phase after the event that ended the phase before it, a
        /// line's first phase after its header). Null when every moment is still ahead.
        /// </summary>
        internal static string FindCurrentRowKey(IList<MissionProfileRow> rows, string lineId, double nowUT)
        {
            if (rows == null || double.IsNaN(nowUT))
                return null;
            string key = null;
            double best = double.NegativeInfinity;
            for (int i = 0; i < rows.Count; i++)
            {
                MissionProfileRow r = rows[i];
                if (!IsMoment(r))
                    continue;
                // A quiet placed part's line draws no row: its Part placed row (on the kerbal's
                // line) stands in for it, so watching the part marks that row. So does a Breakup
                // row for the pieces it folds.
                if (lineId != null && !string.Equals(r.LineId, lineId, StringComparison.Ordinal)
                    && !r.FoldedLineIds.Contains(lineId))
                    continue;
                if (IsAhead(TargetUTFor(r), nowUT))
                    continue;
                if (r.UT >= best)
                {
                    best = r.UT;
                    key = r.Key;
                }
            }
            return key;
        }

        /// <summary>
        /// The row that shows the current mark: <paramref name="key"/> itself when it is drawn,
        /// else its nearest drawn ancestor (a burn inside a closed group marks the group). Null
        /// when neither is drawn. Bounded by the row count, so a malformed parent cycle cannot spin.
        /// </summary>
        internal static string ShownRowKey(IList<MissionProfileRow> rows, string key, Func<string, bool> isShown)
        {
            if (rows == null || string.IsNullOrEmpty(key) || isShown == null)
                return null;
            var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && !string.IsNullOrEmpty(rows[i].Key) && !parentOf.ContainsKey(rows[i].Key))
                    parentOf[rows[i].Key] = rows[i].ParentKey;
            for (int guard = 0; !string.IsNullOrEmpty(key) && guard <= parentOf.Count; guard++)
            {
                if (isShown(key))
                    return key;
                if (!parentOf.TryGetValue(key, out string parent))
                    return null;
                key = parent;
            }
            return null;
        }

        /// <summary>
        /// The seam's <c>to=next</c>: the moment with the earliest target ahead of the clock, on
        /// <paramref name="lineId"/> when one is given (the watched vessel's line).
        /// </summary>
        internal static MissionProfileRow FindNextMoment(IList<MissionProfileRow> rows, double nowUT, string lineId = null)
        {
            return Pick(rows, nowUT, earliest: true, lineId: lineId);
        }

        /// <summary>The seam's <c>to=last</c>: the moment with the latest target ahead of the clock, on the line when given.</summary>
        internal static MissionProfileRow FindLastMoment(IList<MissionProfileRow> rows, double nowUT, string lineId = null)
        {
            return Pick(rows, nowUT, earliest: false, lineId: lineId);
        }

        private static MissionProfileRow Pick(IList<MissionProfileRow> rows, double nowUT, bool earliest, string lineId)
        {
            MissionProfileRow best = null;
            double bestTarget = 0.0;
            if (rows == null)
                return null;
            for (int i = 0; i < rows.Count; i++)
            {
                MissionProfileRow r = rows[i];
                if (!IsMoment(r))
                    continue;
                if (lineId != null && !string.Equals(r.LineId, lineId, StringComparison.Ordinal))
                    continue;
                double t = TargetUTFor(r);
                if (!IsAhead(t, nowUT))
                    continue;
                // Ties keep the first row in table order (a phase before the event that opens it).
                if (best == null || (earliest ? t < bestTarget : t > bestTarget))
                {
                    best = r;
                    bestTarget = t;
                }
            }
            return best;
        }

        /// <summary>The row with this key, or null.</summary>
        internal static MissionProfileRow FindByKey(IList<MissionProfileRow> rows, string key)
        {
            if (rows == null || string.IsNullOrEmpty(key))
                return null;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && string.Equals(rows[i].Key, key, StringComparison.Ordinal))
                    return rows[i];
            return null;
        }

        /// <summary>
        /// The body a row's moment is at: its own location, else the nearest row above it on the
        /// same line that names one (an event shows a location only when it differs from its
        /// phase's), with a biome after a comma dropped. Null when nothing names one.
        /// </summary>
        internal static string BodyFor(IList<MissionProfileRow> rows, MissionProfileRow row)
        {
            if (row == null)
                return null;
            string own = BodyOf(row.Location);
            if (own != null || rows == null)
                return own;
            int at = rows.IndexOf(row);
            for (int i = at - 1; i >= 0; i--)
            {
                MissionProfileRow r = rows[i];
                if (r == null || !string.Equals(r.LineId, row.LineId, StringComparison.Ordinal))
                    continue;
                string b = BodyOf(r.Location);
                if (b != null)
                    return b;
            }
            return null;
        }

        private static string BodyOf(string location)
        {
            if (string.IsNullOrEmpty(location))
                return null;
            int comma = location.IndexOf(',');
            string body = (comma >= 0 ? location.Substring(0, comma) : location).Trim();
            return body.Length == 0 ? null : body;
        }

        /// <summary>The cancel reason of the running row's `x`.</summary>
        internal const string StopReason = "profile-stop";

        /// <summary>
        /// The running row's `x`: stops the jump from the session's next Update. The window's
        /// press and the seam's <c>Rewatch op=jumpstop</c> both call it.
        /// </summary>
        internal static void PressStop()
        {
            RewatchHooks.CallRequestCancelJump(StopReason);
        }

        /// <summary>The request a press on the row (or the seam's row pick) makes.</summary>
        internal static RewatchJumpRequest BuildRequest(IList<MissionProfileRow> rows, MissionProfileRow row, string source)
        {
            return new RewatchJumpRequest
            {
                RowKey = row != null ? row.Key : null,
                LineId = row != null && !row.IsOtherMission ? row.LineId : null,
                Label = row != null ? (row.Element ?? "").Trim() : "",
                Body = BodyFor(rows, row),
                RowUT = row != null ? row.UT : double.NaN,
                TargetUT = TargetUTFor(row),
                LeadSeconds = row != null ? LeadFor(row) : 0.0,
                Source = source,
            };
        }
    }
}
