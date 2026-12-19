using System;
using System.Globalization;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One recording of a member line and the span it flies.</summary>
    internal struct RewatchMemberPiece
    {
        internal string RecordingId;
        internal double StartUT;
        internal double EndUT;
    }

    /// <summary>
    /// Which ghost a Profile jump watches now (docs/dev/design-mission-rewatch.md 13.9,
    /// owner 2026-12-11): the line of the row the jump goes to, or, before that line exists, the
    /// line it separated from, walked up the separation lineage.
    /// </summary>
    internal struct RewatchFollowPick
    {
        /// <summary>The jump's row line is a member line: the follow has a path.</summary>
        internal bool Known;
        /// <summary>The line on the path the watch belongs on now.</summary>
        internal string LineId;
        /// <summary>That line's recording flying now (the piece to hand the watch to).</summary>
        internal string RecordingId;
        /// <summary>The line is the row's own line (the path's end).</summary>
        internal bool OnTargetLine;
        /// <summary>Lines on the path, the root of the separation lineage first.</summary>
        internal int PathLength;
        /// <summary>The path's position of <see cref="LineId"/> (0 = the path's root).</summary>
        internal int PathIndex;
        /// <summary>The row line's start UT (its separation), NaN when unknown.</summary>
        internal double TargetStartUT;
        /// <summary>A token for the log: <c>target-line</c>, <c>ancestor-before-split</c>, <c>no-target-line</c>, ...</summary>
        internal string Why;
        /// <summary>No piece of the line flies at the clock (a gap between two of its recordings): nothing to hand over yet.</summary>
        internal bool InGap;
        /// <summary>The next line on the path after <see cref="LineId"/>, its first recording (built at any warp ahead of its split), or null.</summary>
        internal string UpcomingRecordingId;
        /// <summary>The watch rides the watched vessel to its dock or board into the path (<c>ride-to-join</c>).</summary>
        internal bool Riding;
    }

    /// <summary>What one Update of the jump's follow does.</summary>
    internal enum RewatchFollowStep
    {
        /// <summary>The watch is on the line the path needs now.</summary>
        Keep,
        /// <summary>Hand the watch to <see cref="RewatchFollowPick.RecordingId"/>.</summary>
        Transfer,
        /// <summary>A hand-over is waiting for the far watch to follow it, or the retry is not due.</summary>
        Wait,
        /// <summary>The follow is over: the watch is on the row's line after the jump arrived.</summary>
        Done,
        /// <summary>The follow stops without reaching the row's line (no path, given up).</summary>
        GiveUp,
    }

    /// <summary>
    /// The jump's follow (design 13.9): a Profile jump watches the vessel its row belongs to,
    /// branching at every separation on the way. The Profile's vessel lines nest by separation
    /// lineage (<see cref="MissionProfileLine.ParentLineId"/>), so the path from the row's line up
    /// to the mission's root names, for any clock, the one vessel the watch belongs on: the
    /// deepest line of the path that has started. Before the row's vessel separates the watch is
    /// on the vessel it separates from, and at the separation it takes the row's side. Pure.
    /// </summary>
    internal static class RewatchJumpFollow
    {
        /// <summary>A line counts as started this close before its start UT (the split's frame).</summary>
        internal const double StartEpsilonSeconds = 0.05;
        /// <summary>After the jump arrived, the follow waits this long past the row line's start for the hand-over.</summary>
        internal const double ArrivedGraceSeconds = 10.0;
        /// <summary>
        /// Real seconds between two hand-over attempts after the jump arrived. While the jump runs
        /// the follow tries every Update: at 100x half a real second is 50 game seconds past the split.
        /// </summary>
        internal const double RetryRealSeconds = 0.5;
        /// <summary>Failed hand-overs to one recording before the follow gives up (after the jump arrived; while it runs it keeps trying).</summary>
        internal const int MaxFailedTransfers = 3;
        /// <summary>The longest real time a settle may hold the warp, the switch included; past it the warp starts anyway.</summary>
        internal const double SettleDeadlineRealSeconds = 15.0;
        /// <summary>Real seconds a taken hand-over may wait for the far watch to follow it.</summary>
        internal const double RekeyTimeoutRealSeconds = 3.0;
        /// <summary>
        /// Real seconds the watch may stay on an ended recording of the right line before the follow
        /// moves it: the watch's own auto-follow takes a seam within a few frames when it can.
        /// </summary>
        internal const double EndedPieceRealSeconds = 1.0;
        /// <summary>
        /// Real seconds at 1x on the new vessel before the warp starts, when a fresh jump first moves
        /// the watch to another branch (owner, 2026-12-11: "switch and settle for 2.. 3.. 5 second
        /// before starting the warp so the scene and vessel have time to load").
        /// </summary>
        internal const double StartSettleRealSeconds = 3.0;

        internal const string WhyTargetLine = "target-line";
        internal const string WhyAncestor = "ancestor-before-split";
        internal const string WhyNoTargetLine = "no-target-line";
        internal const string WhyTargetNotMember = "target-not-a-member";
        internal const string WhyNoPiece = "no-piece";
        internal const string WhyRide = "ride-to-join";
        /// <summary>A join counts as before the row's moment up to this much after it.</summary>
        internal const double RideJoinEpsilonSeconds = 0.05;

        /// <summary>
        /// The separation lineage of <paramref name="targetLineId"/>: the root line first, the row's
        /// line last. Empty when the line is not a member. A parent that is no member line is
        /// skipped (the path goes on from its own parent); a cycle stops the walk.
        /// </summary>
        internal static List<RewatchMemberLine> PathTo(IList<RewatchMemberLine> lines, string targetLineId)
        {
            var path = new List<RewatchMemberLine>();
            if (lines == null || string.IsNullOrEmpty(targetLineId))
                return path;
            var byId = new Dictionary<string, RewatchMemberLine>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != null && !string.IsNullOrEmpty(lines[i].LineId) && !byId.ContainsKey(lines[i].LineId))
                    byId[lines[i].LineId] = lines[i];
            RewatchMemberLine at;
            if (!byId.TryGetValue(targetLineId, out at))
                return path;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (at != null && seen.Add(at.LineId))
            {
                path.Add(at);
                RewatchMemberLine parent;
                at = !string.IsNullOrEmpty(at.ParentLineId) && byId.TryGetValue(at.ParentLineId, out parent)
                    ? parent : null;
            }
            path.Reverse();
            return path;
        }

        /// <summary>A line's start: its own, else its first piece's.</summary>
        internal static double LineStartUT(RewatchMemberLine line)
        {
            if (line == null)
                return double.NaN;
            if (IsFinite(line.StartUT))
                return line.StartUT;
            double best = double.NaN;
            for (int i = 0; i < line.Pieces.Count; i++)
                if (IsFinite(line.Pieces[i].StartUT) && (double.IsNaN(best) || line.Pieces[i].StartUT < best))
                    best = line.Pieces[i].StartUT;
            return best;
        }

        /// <summary>The line has started at the clock (an unknown start counts as started).</summary>
        internal static bool HasStarted(RewatchMemberLine line, double nowUT)
        {
            double start = LineStartUT(line);
            return double.IsNaN(start) || double.IsNaN(nowUT) || nowUT >= start - StartEpsilonSeconds;
        }

        /// <summary>
        /// The line's recording flying at the clock: the latest-starting piece whose span holds it,
        /// else the latest piece already started (a gap between pieces), else the first piece.
        /// Null when the line has no piece.
        /// </summary>
        internal static string PieceAt(RewatchMemberLine line, double nowUT)
        {
            if (line == null)
                return null;
            int covering = -1;
            int started = -1;
            int first = -1;
            for (int i = 0; i < line.Pieces.Count; i++)
            {
                RewatchMemberPiece p = line.Pieces[i];
                if (string.IsNullOrEmpty(p.RecordingId))
                    continue;
                if (first < 0 || Earlier(p.StartUT, line.Pieces[first].StartUT))
                    first = i;
                bool begun = !IsFinite(p.StartUT) || nowUT >= p.StartUT - StartEpsilonSeconds;
                if (!begun)
                    continue;
                if (started < 0 || !Earlier(p.StartUT, line.Pieces[started].StartUT))
                    started = i;
                bool notEnded = !IsFinite(p.EndUT) || nowUT <= p.EndUT;
                if (notEnded && (covering < 0 || !Earlier(p.StartUT, line.Pieces[covering].StartUT)))
                    covering = i;
            }
            int pick = covering >= 0 ? covering : (started >= 0 ? started : first);
            return pick >= 0 ? line.Pieces[pick].RecordingId : null;
        }

        /// <summary>The piece of <paramref name="line"/> whose own span holds the clock, or null.</summary>
        internal static string CoveringPieceAt(RewatchMemberLine line, double nowUT)
        {
            string piece = PieceAt(line, nowUT);
            return piece != null && PieceCovers(line, piece, nowUT) ? piece : null;
        }

        // The piece's own span holds the clock (an open span holds it).
        private static bool PieceCovers(RewatchMemberLine line, string recordingId, double nowUT)
        {
            for (int i = 0; i < line.Pieces.Count; i++)
            {
                RewatchMemberPiece p = line.Pieces[i];
                if (!string.Equals(p.RecordingId, recordingId, StringComparison.Ordinal))
                    continue;
                bool begun = !IsFinite(p.StartUT) || nowUT >= p.StartUT - StartEpsilonSeconds;
                bool notEnded = !IsFinite(p.EndUT) || nowUT <= p.EndUT;
                return begun && notEnded;
            }
            return false;
        }

        /// <summary>
        /// The joins the vessel of <paramref name="fromLineId"/> makes into the path to
        /// <paramref name="targetLineId"/> (owner, 2026-12-14: "docking is a natural place where the
        /// camera can transition to the other vessel - we should use it"): the line itself, then each
        /// line its vessel docks with or its kerbal boards (<see cref="RewatchMemberLine.MergesIntoLineId"/>),
        /// up to the first line on the path. Empty when the line is on the path, is no member, never
        /// reaches the path, or reaches it after <paramref name="rowUT"/> (the row's moment; NaN = no
        /// bound). The UT list holds each join's UT (one fewer than the lines).
        /// </summary>
        /// <summary>Every member line's join, <c>line>into@ut</c> joined by commas, or <c>none</c>.</summary>
        internal static string FormatJoins(IList<RewatchMemberLine> lines)
        {
            var parts = new List<string>();
            for (int i = 0; lines != null && i < lines.Count; i++)
                if (lines[i] != null && !string.IsNullOrEmpty(lines[i].MergesIntoLineId))
                    parts.Add(lines[i].LineId + ">" + lines[i].MergesIntoLineId + "@"
                        + lines[i].MergeUT.ToString("F1", CultureInfo.InvariantCulture));
            return parts.Count == 0 ? "none" : string.Join(",", parts.ToArray());
        }

        internal static List<RewatchMemberLine> RideChain(IList<RewatchMemberLine> lines, string targetLineId,
            string fromLineId, double rowUT, out List<double> joinUTs)
        {
            joinUTs = new List<double>();
            var chain = new List<RewatchMemberLine>();
            if (string.IsNullOrEmpty(fromLineId))
                return chain;
            List<RewatchMemberLine> path = PathTo(lines, targetLineId);
            if (path.Count == 0)
                return chain;
            var onPath = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < path.Count; i++)
                onPath.Add(path[i].LineId);
            if (onPath.Contains(fromLineId))
                return chain;
            var byId = new Dictionary<string, RewatchMemberLine>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != null && !string.IsNullOrEmpty(lines[i].LineId) && !byId.ContainsKey(lines[i].LineId))
                    byId[lines[i].LineId] = lines[i];
            RewatchMemberLine at;
            if (!byId.TryGetValue(fromLineId, out at))
                return chain;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (at != null && seen.Add(at.LineId))
            {
                chain.Add(at);
                if (onPath.Contains(at.LineId))
                {
                    double lastJoin = joinUTs.Count > 0 ? joinUTs[joinUTs.Count - 1] : double.NaN;
                    if (!double.IsNaN(rowUT) && !double.IsNaN(lastJoin) && lastJoin > rowUT + RideJoinEpsilonSeconds)
                        break;
                    return chain;
                }
                RewatchMemberLine next;
                if (string.IsNullOrEmpty(at.MergesIntoLineId) || !IsFinite(at.MergeUT)
                    || !byId.TryGetValue(at.MergesIntoLineId, out next))
                    break;
                joinUTs.Add(at.MergeUT);
                at = next;
            }
            joinUTs.Clear();
            chain.Clear();
            return chain;
        }

        /// <summary>
        /// The watch's line now for a jump to a row on <paramref name="targetLineId"/>: the deepest
        /// line of the path that has started at <paramref name="nowUT"/> (the path's root when none
        /// has), and its piece flying then.
        /// </summary>
        internal static RewatchFollowPick Resolve(IList<RewatchMemberLine> lines, string targetLineId, double nowUT)
        {
            return Resolve(lines, targetLineId, nowUT, null, double.NaN);
        }

        /// <summary>
        /// As <see cref="Resolve(IList{RewatchMemberLine}, string, double)"/>, but a jump started on a
        /// vessel off the path that joins it by a dock or a board before the row's moment
        /// (<see cref="RideChain"/> from <paramref name="rideFromLineId"/>) keeps the watch on that
        /// vessel until the join, line by line (<c>ride-to-join</c>); from the last join on the path
        /// rule picks.
        /// </summary>
        internal static RewatchFollowPick Resolve(IList<RewatchMemberLine> lines, string targetLineId, double nowUT,
            string rideFromLineId, double rowUT)
        {
            List<double> joins;
            List<RewatchMemberLine> chain = RideChain(lines, targetLineId, rideFromLineId, rowUT, out joins);
            if (chain.Count > 1 && !double.IsNaN(nowUT) && nowUT < joins[joins.Count - 1])
            {
                int i = 0;
                while (i < joins.Count && nowUT >= joins[i])
                    i++;
                List<RewatchMemberLine> ridePath = PathTo(lines, targetLineId);
                var ride = new RewatchFollowPick
                {
                    Known = true,
                    Riding = true,
                    PathLength = ridePath.Count,
                    PathIndex = 0,
                    TargetStartUT = LineStartUT(ridePath[ridePath.Count - 1]),
                    LineId = chain[i].LineId,
                    OnTargetLine = false,
                    RecordingId = PieceAt(chain[i], nowUT),
                };
                ride.InGap = ride.RecordingId != null && !PieceCovers(chain[i], ride.RecordingId, nowUT);
                ride.Why = ride.RecordingId == null ? WhyNoPiece : WhyRide;
                ride.UpcomingRecordingId = PieceAt(chain[i + 1], joins[i]);
                return ride;
            }
            return ResolvePath(lines, targetLineId, nowUT);
        }

        /// <summary>The ride for the log: <c>a&gt;b@ut&gt;c@ut</c>, or <c>none</c>.</summary>
        internal static string FormatRide(IList<RewatchMemberLine> chain, IList<double> joinUTs)
        {
            if (chain == null || chain.Count < 2)
                return "none";
            var sb = new System.Text.StringBuilder(chain[0].LineId);
            for (int i = 1; i < chain.Count; i++)
                sb.Append('>').Append(chain[i].LineId).Append('@')
                    .Append(joinUTs[i - 1].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static RewatchFollowPick ResolvePath(IList<RewatchMemberLine> lines, string targetLineId, double nowUT)
        {
            var pick = new RewatchFollowPick { TargetStartUT = double.NaN };
            if (string.IsNullOrEmpty(targetLineId))
            {
                pick.Why = WhyNoTargetLine;
                return pick;
            }
            List<RewatchMemberLine> path = PathTo(lines, targetLineId);
            if (path.Count == 0)
            {
                pick.Why = WhyTargetNotMember;
                return pick;
            }
            pick.Known = true;
            pick.PathLength = path.Count;
            pick.TargetStartUT = LineStartUT(path[path.Count - 1]);
            int at = 0;
            for (int i = path.Count - 1; i >= 0; i--)
                if (HasStarted(path[i], nowUT))
                {
                    at = i;
                    break;
                }
            RewatchMemberLine line = path[at];
            pick.PathIndex = at;
            pick.LineId = line.LineId;
            pick.OnTargetLine = at == path.Count - 1;
            pick.RecordingId = PieceAt(line, nowUT);
            pick.InGap = pick.RecordingId != null && !PieceCovers(line, pick.RecordingId, nowUT);
            pick.Why = pick.RecordingId == null ? WhyNoPiece : (pick.OnTargetLine ? WhyTargetLine : WhyAncestor);
            if (at + 1 < path.Count)
                pick.UpcomingRecordingId = PieceAt(path[at + 1], LineStartUT(path[at + 1]));
            return pick;
        }

        /// <summary>
        /// The watch is on the pick's line but on a recording of it that has ended while another one
        /// flies now: at high warp the clock can cross the recording the watch's own auto-follow
        /// waits for, and the camera stays on the ended ghost (todo REWATCH-STUCK-ON-SKIPPED-PIECE).
        /// </summary>
        internal static bool WatchedPieceEnded(IList<RewatchMemberLine> lines, RewatchFollowPick pick,
            string watchedRecordingId, string watchedLineId, double nowUT)
        {
            if (!pick.Known || pick.InGap || lines == null || double.IsNaN(nowUT)
                || string.IsNullOrEmpty(pick.RecordingId) || string.IsNullOrEmpty(watchedRecordingId)
                || string.Equals(pick.RecordingId, watchedRecordingId, StringComparison.Ordinal)
                || !string.Equals(watchedLineId, pick.LineId, StringComparison.Ordinal))
                return false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] == null || !string.Equals(lines[i].LineId, pick.LineId, StringComparison.Ordinal))
                    continue;
                for (int k = 0; k < lines[i].Pieces.Count; k++)
                    if (string.Equals(lines[i].Pieces[k].RecordingId, watchedRecordingId, StringComparison.Ordinal))
                        return IsFinite(lines[i].Pieces[k].EndUT) && nowUT > lines[i].Pieces[k].EndUT;
            }
            return false;
        }

        /// <summary>
        /// One Update of the follow. A watch already on the pick's line keeps it, and once the jump
        /// arrived on the row's own line the follow is done. A hand-over waiting for the far watch
        /// waits. Otherwise the watch goes to the pick's piece: every Update while the jump runs (the
        /// row's ghost may be built a few frames after its split), at most every
        /// <see cref="RetryRealSeconds"/> after the arrival; after <see cref="MaxFailedTransfers"/> refusals, or once the
        /// jump arrived and the row's line started more than <see cref="ArrivedGraceSeconds"/> ago
        /// with the watch still elsewhere, the follow gives up and the watch stays where it is.
        /// The arrival UT (NaN while the jump runs or when unknown) sets that grace: the follow
        /// waits <see cref="ArrivedGraceSeconds"/> past the later of the arrival and the target
        /// line's start, never less. A watch on an ended recording of the pick's line
        /// (<paramref name="endedPieceRealS"/>, the real seconds of <see cref="WatchedPieceEnded"/>,
        /// NaN = not so) is not done: after <see cref="EndedPieceRealSeconds"/> it is handed over
        /// like one on another line.
        /// </summary>
        internal static RewatchFollowStep DecideTick(RewatchFollowPick pick, string watchedLineId, bool jumpRunning,
            double nowUT, double arrivedUT, bool awaitingRekey, double realSinceLastAttempt, int failedTransfers,
            double endedPieceRealS = double.NaN)
        {
            if (!pick.Known || string.IsNullOrEmpty(pick.RecordingId))
                return RewatchFollowStep.GiveUp;
            bool onLine = string.Equals(watchedLineId, pick.LineId, StringComparison.Ordinal);
            if (onLine && double.IsNaN(endedPieceRealS))
                return !jumpRunning && pick.OnTargetLine ? RewatchFollowStep.Done : RewatchFollowStep.Keep;
            if (onLine && endedPieceRealS < EndedPieceRealSeconds)
                return RewatchFollowStep.Keep;
            if (awaitingRekey)
                return RewatchFollowStep.Wait;
            if (!jumpRunning)
            {
                double from = IsFinite(pick.TargetStartUT) ? pick.TargetStartUT : double.NaN;
                if (IsFinite(arrivedUT) && (double.IsNaN(from) || arrivedUT > from))
                    from = arrivedUT;
                if (!double.IsNaN(from) && nowUT > from + ArrivedGraceSeconds)
                    return RewatchFollowStep.GiveUp;
            }
            // A gap between the line's recordings: no ghost to hand over to until its next piece.
            if (pick.InGap)
                return RewatchFollowStep.Wait;
            // While the jump runs a refused hand-over is tried again (the ghost may not be drawn
            // yet at that warp); only after the arrival do refusals give up.
            if (!jumpRunning && failedTransfers >= MaxFailedTransfers)
                return RewatchFollowStep.GiveUp;
            if (!jumpRunning && !double.IsNaN(realSinceLastAttempt) && realSinceLastAttempt < RetryRealSeconds)
                return RewatchFollowStep.Wait;
            return RewatchFollowStep.Transfer;
        }

        /// <summary>
        /// Whether a jump's first hand-over holds the warp (owner, 2026-12-11): the jump (a fresh
        /// one or a retarget, both a press of <c>&gt;&gt;&gt;</c>) starts on another branch than
        /// the one its follow needs now (<paramref name="watchedLineId"/> is not the pick's line).
        /// An unknown pick, a pick in a gap and a watch already on the pick's line warp at once.
        /// </summary>
        internal static bool StartNeedsSettle(RewatchFollowPick pick, string watchedLineId)
        {
            return pick.Known && !pick.InGap && !string.IsNullOrEmpty(pick.RecordingId)
                && !string.Equals(watchedLineId, pick.LineId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the settle still holds the warp: until the watch is on the pick's line
        /// (<paramref name="settledRealS"/> NaN), then <see cref="StartSettleRealSeconds"/> real
        /// seconds counted while not paused, at most <see cref="SettleDeadlineRealSeconds"/> from
        /// the press (<paramref name="sincePressRealS"/>).
        /// </summary>
        internal static bool SettleHolds(double settledRealS, double sincePressRealS)
        {
            if (!double.IsNaN(sincePressRealS) && sincePressRealS >= SettleDeadlineRealSeconds)
                return false;
            return double.IsNaN(settledRealS) || settledRealS < StartSettleRealSeconds;
        }

        /// <summary>
        /// The cycle key during a warp (owner card 2026-12-11, "Yes, during any warp"): in a
        /// rewatch's Watching state, a <c>[</c> or <c>]</c> while time runs above 1x
        /// (<paramref name="rate"/> past 1, either warp mode) or a Profile jump runs or waits to
        /// start only drops time to 1x (the jump stopped); the next press steps the watch.
        /// </summary>
        internal static bool CycleKeyDropsToRealTime(bool watching, float rate, bool jumpRunningOrQueued)
        {
            return watching && (jumpRunningOrQueued || rate > 1.0001f);
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        // a starts before b; an unknown start sorts last.
        private static bool Earlier(double a, double b)
        {
            if (!IsFinite(a))
                return false;
            return !IsFinite(b) || a < b;
        }
    }
}
