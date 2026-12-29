using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The version-4 part of the optimization pass (docs/dev/design-split-rule-v4.md 3.9): the
    /// judgment at the start of the pass, the cut set the split scan and the merge guard read
    /// during it, and the clear at its end. Only rows stamped version 4 or 5 and pending are judged,
    /// so a pass over rows stamped 1, 2 or 3 does nothing here.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        /// <summary>Test hook: when above zero, <c>RecordingOptimizer.SplitRuleVersionCurrent</c>
        /// reads this version (a cell that pins the version-3 stamps forces 3). Zero in every
        /// player build; no setting or environment hook writes it.</summary>
        internal static int CurrentVersionForTesting;

        /// <summary>One kept cut of the pass's cut set, with the fences that bound its
        /// maneuver (NaN when none): the scan's placement may not move it past either.</summary>
        internal sealed class PassCut
        {
            internal double UT;
            internal string Role;
            internal Rule Rule;
            internal double FenceBefore = double.NaN;
            internal double FenceAfter = double.NaN;
        }

        /// <summary>What one pass judged: the cut set per line, the lines each recording is a
        /// piece of (a split's second half inherits its original's), and the trees it held.</summary>
        internal sealed class PassState
        {
            internal readonly Dictionary<string, List<PassCut>> CutsByLine = new Dictionary<string, List<PassCut>>(StringComparer.Ordinal);
            internal readonly Dictionary<string, List<string>> LinesOfRec = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            internal readonly HashSet<string> HeldTrees = new HashSet<string>(StringComparer.Ordinal);
            internal int Lines, Cuts, Placed, Moved, Dropped, OwnBodies;
        }

        /// <summary>The pass in progress (null outside a pass). Set by <see cref="BeginPass"/>,
        /// cleared by <see cref="EndPass"/>.</summary>
        private static PassState activePass;

        internal static PassState ActivePassForTesting => activePass;

        /// <summary>Forgets the pass in progress (the pass's finally, so a throw inside the rounds
        /// leaves no cut set for a later merge to read).</summary>
        internal static void ForgetPass() => activePass = null;

        /// <summary>A pending row: stamped version 4 or 5 and not organized yet.</summary>
        internal static bool IsPendingRow(Recording rec)
            => rec != null && IsCausalVersion(rec.SplitRuleVersion) && rec.SplitPending;

        /// <summary>An organized row of version 4 or 5 (1.6): every later pass leaves it as it is.</summary>
        internal static bool IsOrganizedRow(Recording rec)
            => rec != null && IsCausalVersion(rec.SplitRuleVersion) && !rec.SplitPending;

        /// <summary>
        /// The judgment at the start of the pass (3.9 steps 1 to 4): for every committed tree with
        /// a pending version-4 row the judgment covers, and no row held (a route source, a live
        /// copy), every line with a pending piece is normalized,
        /// read from stored facts (<see cref="LoadCommitFacts"/>) and judged with the fixed tier
        /// set; its kept cuts inside pending rows become the line's cut set. A NotCommitted Re-Fly
        /// attempt is judged on its line but the scan never cuts it and the end of the pass keeps
        /// it pending (1.6), so the merge's pass still judges the origin's line (5.3). Runs before the merge
        /// and split rounds and before the boring-tail trim. One Info summary when anything was
        /// judged.
        /// </summary>
        internal static void BeginPass(IReadOnlyList<Recording> recordings, ICollection<string> heldIds,
            IReadOnlyList<RecordingTree> trees, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            activePass = null;
            if (recordings == null || trees == null) return;
            bool anyPending = false;
            for (int i = 0; i < recordings.Count && !anyPending; i++)
                anyPending = IsPendingRow(recordings[i]) && JudgmentCovers(recordings[i]);
            if (!anyPending) return;

            // R8 (design 7.1): the judgment is timed so a large career's cost reads off the log.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var state = new PassState();
            List<RecordingSupersedeRelation> rels = supersedes?.ToList() ?? new List<RecordingSupersedeRelation>();
            var seenTrees = new HashSet<string>(StringComparer.Ordinal);
            int pendingPieces = 0, normalized = 0;
            BodySystem running = null;
            foreach (RecordingTree tree in trees)
            {
                if (tree?.Recordings == null || tree.Id == null || !seenTrees.Add(tree.Id)) continue;
                bool pending = false, held = false;
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (IsPendingRow(rec) && JudgmentCovers(rec)) pending = true;
                    if (rec?.RecordingId != null && heldIds != null && heldIds.Contains(rec.RecordingId)) held = true;
                    // Bodies that cannot be read now: not judged, so the end of the pass keeps the rows pending.
                    if (AsksForOwnBodies(rec) && (running = running ?? RunningSystem()) == null) held = true;
                }
                if (!pending) continue;
                if (held)
                {
                    state.HeldTrees.Add(tree.Id);
                    continue;
                }
                foreach (LineInput line in BuildLines(tree, rels))
                {
                    if (!line.Pieces.Any(p => IsPendingRow(p.Rec))) continue;
                    string lineKey = tree.Id + "|" + (line.Key ?? state.Lines.ToString(CultureInfo.InvariantCulture));
                    foreach (LinePiece p in line.Pieces)
                    {
                        if (!IsPendingRow(p.Rec)) continue;
                        pendingPieces++;
                        if (RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                                p.Rec, markDirty: true, context: "SplitRuleV4.BeginPass").AnyMutation)
                            normalized++;
                        AddLineOf(state, p.Rec.RecordingId, lineKey);
                    }
                    LoadCommitFacts(line);
                    bool byOwnBodies = line.Pieces.Any(p => AsksForOwnBodies(p.Rec));
                    Judgment j;
                    using (JudgeBy(byOwnBodies ? running : null))
                        j = Judge(line, FixedTierOptions(log: true));
                    if (byOwnBodies) state.OwnBodies++;
                    state.Lines++;
                    var cuts = new List<PassCut>();
                    foreach (CutCandidate c in j.Kept)
                    {
                        if (c.CutRec == null || c.AtPieceEdge || !IsPendingRow(c.CutRec)) continue;
                        cuts.Add(new PassCut
                        {
                            UT = c.CutUT, Role = c.Role, Rule = c.Rule,
                            FenceBefore = c.M?.FenceBefore ?? double.NaN, FenceAfter = c.M?.FenceAfter ?? double.NaN,
                        });
                    }
                    state.CutsByLine[lineKey] = cuts;
                    state.Cuts += cuts.Count;
                }
            }
            activePass = state;
            clock.Stop();
            ParsekLog.Info("Optimizer", string.Format(CultureInfo.InvariantCulture,
                "Split rules v4: judged lines={0} pending-pieces={1} normalized={2} cut-set={3} held-trees={4} ms={5:F1}{6}",
                state.Lines, pendingPieces, normalized, state.Cuts, state.HeldTrees.Count, clock.Elapsed.TotalMilliseconds,
                state.OwnBodies > 0 ? " lines-by-own-bodies=" + state.OwnBodies.ToString(CultureInfo.InvariantCulture) : ""));
        }

        private static void AddLineOf(PassState state, string recId, string lineKey)
        {
            if (recId == null) return;
            if (!state.LinesOfRec.TryGetValue(recId, out List<string> keys))
                state.LinesOfRec[recId] = keys = new List<string>();
            if (!keys.Contains(lineKey)) keys.Add(lineKey);
        }

        /// <summary>The cut set entry of a row's lines at <paramref name="ut"/>, or null.</summary>
        private static PassCut FindPassCut(PassState state, Recording rec, double ut, out List<PassCut> owner)
        {
            owner = null;
            if (state == null || rec?.RecordingId == null || !state.LinesOfRec.TryGetValue(rec.RecordingId, out List<string> keys))
                return null;
            foreach (string key in keys)
            {
                if (!state.CutsByLine.TryGetValue(key, out List<PassCut> cuts)) continue;
                foreach (PassCut c in cuts)
                    if (Math.Abs(c.UT - ut) < CoincideSeconds)
                    {
                        owner = cuts;
                        return c;
                    }
            }
            return null;
        }

        /// <summary>The scan's version-4 test (3.9): a pending row's section boundary that sits on
        /// an entry of its line's cut set. The scan asks only where version 2 found no boundary.</summary>
        internal static bool IsPassCut(Recording rec, int sectionIndex, out string role)
        {
            role = null;
            PassState state = activePass;
            if (state == null || !IsPendingRow(rec) || !JudgmentCovers(rec)) return false;
            if (rec.TrackSections == null || sectionIndex <= 0 || sectionIndex >= rec.TrackSections.Count) return false;
            PassCut c = FindPassCut(state, rec, rec.TrackSections[sectionIndex].startUT, out _);
            if (c == null) return false;
            role = c.Role;
            return true;
        }

        /// <summary>
        /// The scan's placement of a version-4 cut (3.9, owner ruling Q18): the entry at
        /// <paramref name="sectionIndex"/> moves to <paramref name="placedIndex"/>, so the merge
        /// guard reads the placed UT. A refused placement (negative) drops it, and so does a move
        /// past a fence of its maneuver (a cut never crosses a fence, 3.2). One Verbose line per
        /// call. Returns false when the entry was dropped.
        /// </summary>
        internal static bool PlacePassCut(Recording rec, int sectionIndex, int placedIndex)
        {
            PassState state = activePass;
            if (state == null || rec?.TrackSections == null || sectionIndex <= 0 || sectionIndex >= rec.TrackSections.Count)
                return placedIndex >= 0;
            double ut = rec.TrackSections[sectionIndex].startUT;
            PassCut c = FindPassCut(state, rec, ut, out List<PassCut> owner);
            if (c == null) return placedIndex >= 0;
            if (placedIndex < 0 || placedIndex >= rec.TrackSections.Count)
            {
                Drop(state, rec, c, owner, "discontinuity");
                return false;
            }
            double placed = rec.TrackSections[placedIndex].startUT;
            if ((!double.IsNaN(c.FenceBefore) && placed < c.FenceBefore - CoincideSeconds)
                || (!double.IsNaN(c.FenceAfter) && placed > c.FenceAfter + CoincideSeconds))
            {
                Drop(state, rec, c, owner, "across-fence");
                return false;
            }
            if (placedIndex != sectionIndex) state.Moved++;
            state.Placed++;
            c.UT = placed;
            ParsekLog.Verbose("Optimizer", string.Format(CultureInfo.InvariantCulture,
                "Maneuver cut placed: rec={0} ut={1:F1} rule={2} placed={3:F1}", rec.RecordingId, ut, RuleLabel(c.Rule), placed));
            return true;
        }

        /// <summary>The split guard refused a version-4 cut: the entry is dropped (3.9).</summary>
        internal static void DropPassCut(Recording rec, int sectionIndex, string reason)
        {
            PassState state = activePass;
            if (state == null || rec?.TrackSections == null || sectionIndex <= 0 || sectionIndex >= rec.TrackSections.Count) return;
            PassCut c = FindPassCut(state, rec, rec.TrackSections[sectionIndex].startUT, out List<PassCut> owner);
            if (c != null) Drop(state, rec, c, owner, reason);
        }

        private static void Drop(PassState state, Recording rec, PassCut c, List<PassCut> owner, string reason)
        {
            owner?.Remove(c);
            state.Dropped++;
            ParsekLog.Verbose("Optimizer", string.Format(CultureInfo.InvariantCulture,
                "Maneuver cut placed: rec={0} ut={1:F1} rule={2} dropped reason={3}", rec.RecordingId, c.UT, RuleLabel(c.Rule), reason));
        }

        /// <summary>A split in the pass: the second half is a piece of the original's lines.</summary>
        internal static void NotePassSplit(Recording original, Recording second)
        {
            PassState state = activePass;
            if (state == null || original?.RecordingId == null || second?.RecordingId == null) return;
            if (!state.LinesOfRec.TryGetValue(original.RecordingId, out List<string> keys)) return;
            foreach (string key in keys) AddLineOf(state, second.RecordingId, key);
        }

        /// <summary>The cut a second half starts at, or null when it starts at none.</summary>
        internal static PassCut PassCutAt(Recording second)
        {
            if (second == null) return null;
            return FindPassCut(activePass, second, second.StartUT, out _);
        }

        /// <summary>The role of the first half of a version-4 cut (3.8): its content-read role,
        /// unless that is unclassified (space or none), when the cut names it as version 3's do.</summary>
        internal static string HeadRoleAt(string contentRole, Rule rule)
        {
            if (contentRole != null && !string.Equals(contentRole, RecordingOptimizer.SegmentRoles.Space, StringComparison.Ordinal))
                return contentRole;
            switch (rule)
            {
                case Rule.L1:
                case Rule.L2:
                case Rule.A6:
                    return RecordingOptimizer.SegmentRoles.Orbit;
                case Rule.L4:
                case Rule.A2:
                case Rule.A3:
                    return RecordingOptimizer.SegmentRoles.Transfer;
                case Rule.A1:
                    return RecordingOptimizer.SegmentRoles.Circularization;
                case Rule.A4:
                    return RecordingOptimizer.SegmentRoles.Injection;
                default:
                    return contentRole;
            }
        }

        /// <summary>A version-4 row whose role the version-2 re-read leaves alone (3.8): an
        /// organized row, and a pending row the pass already named (a cut's role is causal and
        /// never re-read); a pending row with no role still gets its start role.</summary>
        internal static bool KeepsRole(Recording rec)
            => rec != null && IsCausalVersion(rec.SplitRuleVersion) && (!rec.SplitPending || rec.SegmentRole != null);

        /// <summary>The cut set the merge guard reads for a row: the entries of its lines (null
        /// outside a pass or when the row is on no judged line).</summary>
        internal static ICollection<double> PassCutSet(Recording rec)
        {
            PassState state = activePass;
            if (state == null || rec?.RecordingId == null || !state.LinesOfRec.TryGetValue(rec.RecordingId, out List<string> keys))
                return null;
            var uts = new List<double>();
            foreach (string key in keys)
                if (state.CutsByLine.TryGetValue(key, out List<PassCut> cuts))
                    foreach (PassCut c in cuts) uts.Add(c.UT);
            return uts;
        }

        /// <summary>
        /// The end of the pass (3.9): clears the flag and the marker on every pending row of a
        /// judged line (a split's halves included), and on every pending EVA or debris row the
        /// rounds covered; a row the pass skipped keeps both (NotCommitted, superseded, a player
        /// loop range, a route source, a tree held by a live copy). Then forgets the cut set. One
        /// Info summary per pass that judged or cleared anything.
        /// </summary>
        internal static int EndPass(IReadOnlyList<Recording> recordings, ICollection<string> heldIds,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            PassState state = activePass;
            activePass = null;
            if (recordings == null) return 0;
            // The Old side of a supersede row (a superseded row the pass never splits or merges).
            var superseded = new HashSet<string>(StringComparer.Ordinal);
            if (supersedes != null)
                foreach (RecordingSupersedeRelation r in supersedes)
                    if (!string.IsNullOrEmpty(r?.OldRecordingId)) superseded.Add(r.OldRecordingId);
            var judged = new HashSet<string>(StringComparer.Ordinal);
            var covered = new HashSet<string>(StringComparer.Ordinal);
            int kept = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (!IsPendingRow(rec) || rec.RecordingId == null) continue;
                bool skipped = rec.MergeState == MergeState.NotCommitted
                    || (heldIds != null && heldIds.Contains(rec.RecordingId))
                    || (rec.TreeId != null && state != null && state.HeldTrees.Contains(rec.TreeId))
                    || RecordingOptimizer.HasPlayerLoopRange(rec)
                    || superseded.Contains(rec.RecordingId);
                if (skipped) { kept++; continue; }
                if (JudgmentCovers(rec))
                {
                    if (state != null && state.LinesOfRec.ContainsKey(rec.RecordingId)) judged.Add(rec.RecordingId);
                    else kept++;
                }
                else covered.Add(rec.RecordingId);
            }
            int cleared = ClearPendingAfterPass(recordings, judged, covered);
            if (cleared > 0)
                for (int i = 0; i < recordings.Count; i++)
                {
                    string id = recordings[i]?.RecordingId;
                    if (id != null && (judged.Contains(id) || covered.Contains(id))) recordings[i].FilesDirty = true;
                }
            if (state != null || cleared > 0)
                ParsekLog.Info("Optimizer", string.Format(CultureInfo.InvariantCulture,
                    "Organized: rows={0} (judged={1} eva-or-debris={2}) still-pending={3} cuts placed={4} moved={5} dropped={6}",
                    cleared, judged.Count, covered.Count, kept,
                    state?.Placed ?? 0, state?.Moved ?? 0, state?.Dropped ?? 0));
            return cleared;
        }
    }
}
