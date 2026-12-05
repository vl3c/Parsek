using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Split rule version 4, the stored state of a row (docs/dev/design-split-rule-v4.md 1.6,
    /// 3.9, 5.4, 6.1): which rows the first stamp flags pending, which row ends are commit
    /// ends, how a later pass reads both back from the rows alone, which rows a pass clears,
    /// and the linked old tip of 5.4. Pure over the recordings; called only by tests while
    /// version 3 is current (design 7.3 wires it).
    /// </summary>
    internal static partial class SplitRuleV4
    {
        /// <summary>The rule version this judgment implements (the value design 1.5 gives
        /// <c>SplitRuleVersionManeuverCuts</c>).</summary>
        internal const int Version = 4;

        /// <summary>The judgment covers a row: neither an EVA kerbal (version 1 rules) nor
        /// debris (the version-2 environment rules only). <see cref="BuildLines"/> starts no
        /// line on either (1.6, 3.6 Exclusions).</summary>
        internal static bool JudgmentCovers(Recording rec)
            => rec != null && rec.EvaCrewName == null && !rec.IsDebris;

        /// <summary>
        /// What the first stamp sets (1.6, revision 6): both stamp helpers set
        /// <see cref="Recording.SplitPending"/> on every row they stamp version 4, EVA kerbals
        /// and debris included, because the commit's pass must still run the version 1 and 2
        /// rules on those once. Nothing else is flagged.
        /// </summary>
        internal static bool PendingAtFirstStamp(Recording rec, int stampedVersion)
            => rec != null && stampedVersion == Version;

        /// <summary>
        /// The end of the pass (1.6, 3.9, revision 6): the flag is cleared on a pending row the
        /// pass judged (<paramref name="judgedIds"/>, rows of a judged line) and on a pending
        /// row the judgment does not cover (EVA, debris) that the pass's merge and split rounds
        /// covered (<paramref name="coveredIds"/>: committed, not superseded, not a loop range,
        /// not a route source, its tree not held by a live copy). A row cleared here loses its
        /// commit-end marker with the flag. Any other row keeps both. Returns the rows cleared.
        /// </summary>
        internal static int ClearPendingAfterPass(IEnumerable<Recording> rows,
            ICollection<string> judgedIds, ICollection<string> coveredIds)
        {
            int cleared = 0;
            if (rows == null) return 0;
            foreach (Recording rec in rows)
            {
                if (rec == null || !rec.SplitPending || rec.RecordingId == null) continue;
                bool done = JudgmentCovers(rec)
                    ? judgedIds != null && judgedIds.Contains(rec.RecordingId)
                    : coveredIds != null && coveredIds.Contains(rec.RecordingId);
                if (!done) continue;
                rec.SplitPending = false;
                rec.SplitCommitEnd = false;
                cleared++;
            }
            return cleared;
        }

        /// <summary>
        /// The commit's marker (3.9, revision 6; every row kind since revision 8): at a commit,
        /// every pending version-4 row of the committed tree that ends its own vessel's path
        /// (no successor in <see cref="PathSuccessors"/>, the walk the lines read, and not the
        /// Old side of a supersede row) is marked <see cref="Recording.SplitCommitEnd"/>. Its end
        /// is then a commit's end. EVA kerbals and debris are marked too: no line starts on them,
        /// but a later flight can still be appended after one (5.4), and the merge guard reads
        /// the marker on the row itself. The one mechanism: the 5.4 append writes no marker, the
        /// old tip carries the one its own commit wrote. Called once per commit, after the stamps
        /// and before the pass. Returns the rows marked.
        /// </summary>
        internal static int MarkCommitEnds(RecordingTree tree, IList<RecordingSupersedeRelation> supersedes)
        {
            if (tree?.Recordings == null) return 0;
            var oldToNew = new Dictionary<string, string>(StringComparer.Ordinal);
            if (supersedes != null)
                foreach (RecordingSupersedeRelation r in supersedes)
                    if (r != null && !string.IsNullOrEmpty(r.OldRecordingId) && !string.IsNullOrEmpty(r.NewRecordingId))
                        oldToNew[r.OldRecordingId] = r.NewRecordingId;
            var bps = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
            foreach (BranchPoint bp in tree.BranchPoints) if (bp?.Id != null) bps[bp.Id] = bp;
            Dictionary<string, string> next = PathSuccessors(tree, bps, oldToNew, new Dictionary<string, int>(StringComparer.Ordinal));
            int marked = 0;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec?.RecordingId == null || next.ContainsKey(rec.RecordingId) || oldToNew.ContainsKey(rec.RecordingId)) continue;
                if (!rec.SplitPending || rec.SplitRuleVersion != Version || rec.SplitCommitEnd) continue;
                rec.SplitCommitEnd = true;
                marked++;
            }
            return marked;
        }

        /// <summary>
        /// The one derivation the pass calls (3.9 step 2, revision 6), from stored facts alone,
        /// so it reads the same after any save and load: the line's commit ends are the ends of
        /// its pending version-4 pieces that carry the commit marker, other than the line's last
        /// piece (whose end is the line's end); the organized end is the end of the last piece
        /// that is not pending and comes before a pending piece (a pass judges a whole line, so
        /// a line's pending pieces follow its organized ones), NaN when there is none. Fills
        /// <see cref="LineInput.CommitEnds"/> (sorted) and <see cref="LineInput.OrganizedUntilUT"/>;
        /// leaves the prior cuts, which only the measurement reports, empty.
        /// </summary>
        internal static void LoadCommitFacts(LineInput line)
        {
            if (line == null) return;
            line.CommitEnds.Clear();
            line.OrganizedUntilUT = double.NaN;
            double lastSettledEnd = double.NaN;
            for (int i = 0; i < line.Pieces.Count; i++)
            {
                Recording rec = line.Pieces[i].Rec;
                if (rec == null) continue;
                bool pending = rec.SplitPending && rec.SplitRuleVersion == Version;
                if (!pending)
                {
                    lastSettledEnd = rec.EndUT;
                    continue;
                }
                if (!double.IsNaN(lastSettledEnd)) line.OrganizedUntilUT = lastSettledEnd;
                if (rec.SplitCommitEnd && i < line.Pieces.Count - 1) line.CommitEnds.Add(rec.EndUT);
            }
            line.CommitEnds.Sort();
        }

        /// <summary>The direct commit's marker (1.5): a recording committed alone, outside a
        /// committed tree, ends its own path. Returns 1 when it marked it.</summary>
        internal static int MarkCommitEndAlone(Recording rec)
        {
            if (rec == null || !rec.SplitPending || rec.SplitRuleVersion != Version || rec.SplitCommitEnd) return 0;
            rec.SplitCommitEnd = true;
            return 1;
        }

        /// <summary>
        /// The version-4 merge guard (3.9 "The merge guard", revision 7): the pure predicate
        /// <c>CanAutoMerge</c>'s version-4 branch calls for two consecutive chain pieces
        /// <paramref name="first"/> then <paramref name="second"/>, reading the two rows and the
        /// pass's cut set alone. Returns the refusal reason, or null when version 4 does not
        /// refuse (the other checks of <c>CanAutoMerge</c> still apply; null too when neither row
        /// is version 4). In order:
        /// "organized": either row is a version-4 row without the pending flag. This is what
        /// keeps two commits apart on every pass after the one that judged them, a cold load
        /// included: both rows are then organized, a fact the save keeps (version 4, no key).
        /// "commit-end": <paramref name="first"/> carries the commit marker, so the join would
        /// be at a commit end and put a later commit's flight inside this commit's row (1.6,
        /// 5.4). This holds from the commit to the end of the pass that judges the line, while
        /// both rows are pending; the pass clears the marker only after its merge rounds.
        /// "cut-set": the join is at a UT of the line's version-4 cut set.
        /// </summary>
        internal static string MergeRefusal(Recording first, Recording second, ICollection<double> cutSet)
        {
            if (first == null || second == null) return null;
            bool v4First = first.SplitRuleVersion == Version, v4Second = second.SplitRuleVersion == Version;
            if (!v4First && !v4Second) return null;
            // A line never holds a pending row before an organized one, so the second row's
            // half is unreachable today; it is kept because it errs toward refusing.
            if ((v4First && !first.SplitPending) || (v4Second && !second.SplitPending)) return "organized";
            if (v4First && first.SplitCommitEnd) return "commit-end";
            if (cutSet != null)
            {
                double at = first.EndUT;
                foreach (double ut in cutSet)
                    if (Math.Abs(ut - at) < CoincideSeconds) return "cut-set";
            }
            return null;
        }

        /// <summary>
        /// The new recording 5.4 appends after an old tip (revision 7): version 4, pending, and
        /// WITHOUT the commit marker, whatever the source it was made from carried (a deep clone
        /// of the live copy would carry the old tip's marker once the copy line of 1.5 exists).
        /// Its own commit marks it later, through <see cref="MarkCommitEnds"/>, when it is still
        /// its path's end then; the old tip keeps the marker its own commit wrote.
        /// </summary>
        internal static void StartAppendedPiece(Recording rec)
        {
            if (rec == null) return;
            rec.SplitRuleVersion = Version;
            rec.SplitPending = true;
            rec.SplitCommitEnd = false;
        }

        /// <summary>
        /// The Re-Fly splitter's HEAD (5.3, revision 7). The Re-Fly merge runs the optimization
        /// pass before the splitter (MergeDialog.Commit.cs, the pass after the commit and before
        /// <c>TryCommitReFlySupersede</c>), and with no supersede row yet that pass judges the
        /// origin's line as its own commit read it, so HEAD is normally cut from an organized row
        /// and is organized. When that pass skipped the origin's line (a route source, a held
        /// live copy), HEAD would stay pending with no marker and be judged later on a line its
        /// commit never saw (HEAD and the fork). Instead it is organized as it stands: the flag
        /// and the marker are cleared, so it keeps its rows uncut (fewer rows, never a reading
        /// its commit did not have). Returns true when it cleared anything.
        /// </summary>
        internal static bool OrganizeHeadAtSplit(Recording head)
        {
            if (head == null || head.SplitRuleVersion != Version || !(head.SplitPending || head.SplitCommitEnd)) return false;
            head.SplitPending = false;
            head.SplitCommitEnd = false;
            return true;
        }

        /// <summary>
        /// A row a Re-Fly supersedes (5.3, 6.3, revision 7) is never on a line again (the line
        /// reads the fork in its place) and the pass skips it, so nothing would ever clear its
        /// flag or the marker the splitter moved to TIP. <c>SupersedeCommit</c> clears both on
        /// every row it supersedes. Returns the rows cleared.
        /// </summary>
        internal static int ClearOnSupersede(IEnumerable<Recording> superseded)
        {
            int cleared = 0;
            if (superseded == null) return 0;
            foreach (Recording rec in superseded)
            {
                if (rec == null || !(rec.SplitPending || rec.SplitCommitEnd)) continue;
                rec.SplitPending = false;
                rec.SplitCommitEnd = false;
                cleared++;
            }
            return cleared;
        }

        /// <summary>
        /// The old tip of 5.4: a version-4 recording that has a chain successor (a later piece of
        /// its <c>ChainId</c> and branch). Its kept terminal fields are commit evidence, not an
        /// ending: the readers of 5.4 (crew end states, the merge partner finder) read it as a
        /// chain middle. A version 1 to 3 recording is never one, so those readers stay as they
        /// are for it (revision 6).
        /// </summary>
        internal static bool IsLinkedOldTip(Recording rec, IEnumerable<Recording> rows)
        {
            if (rec == null || rec.SplitRuleVersion != Version || string.IsNullOrEmpty(rec.ChainId) || rows == null)
                return false;
            foreach (Recording o in rows)
                if (o != null && o != rec && string.Equals(o.ChainId, rec.ChainId, StringComparison.Ordinal)
                    && o.ChainBranch == rec.ChainBranch && o.ChainIndex > rec.ChainIndex)
                    return true;
            return false;
        }
    }
}
