using System;
using System.Collections.Generic;
using System.Text;

namespace Parsek
{
    /// <summary>One row of a block for <see cref="RecordingSectionGrouping.Group"/>: a recording
    /// and its slice (null when no plan covers it).</summary>
    internal struct SectionGroupRow
    {
        public string RecordingId;
        public double StartUT;
        public double EndUT;
        public RecordingSectionSlice Slice;

        public SectionGroupRow(string recordingId, double startUT, double endUT, RecordingSectionSlice slice)
        {
            RecordingId = recordingId;
            StartUT = startUT;
            EndUT = endUT;
            Slice = slice;
        }
    }

    /// <summary>One group: whole rows under one header, and the whole sections they hold.</summary>
    internal sealed class SectionRowGroup
    {
        /// <summary>The group's rows, as indices into the input (drawn order), first to last in time.</summary>
        public readonly List<int> Rows = new List<int>();
        public readonly List<RecordingSection> Sections = new List<RecordingSection>();
        public string Header;
    }

    /// <summary>The grouping of one block's rows (design-mission-profile.md 4.9).</summary>
    internal sealed class SectionRowGrouping
    {
        internal const string ReasonNoSections = "no-sections";
        internal const string ReasonOrderSplitsGroup = "order-splits-a-group";

        public readonly List<SectionRowGroup> Groups = new List<SectionRowGroup>();
        /// <summary>Per input row (drawn order): its group's index, or -1 for a row no plan
        /// covers.</summary>
        public int[] GroupOfRow = new int[0];
        /// <summary>Whether headers are drawn: false when no row has a section, or when the
        /// drawn order would put rows of one group apart (a sort by name or duration), since a
        /// header must never repeat over its own rows.</summary>
        public bool HeadersShown;
        /// <summary>Why <see cref="HeadersShown"/> is false; null when shown.</summary>
        public string Reason;

        /// <summary>The group whose header is drawn over row <paramref name="row"/> (input
        /// order), or -1: no group, headers not shown, or a group with no header text.</summary>
        internal int HeadedGroupOf(int row)
        {
            if (!HeadersShown || row < 0 || row >= GroupOfRow.Length) return -1;
            int g = GroupOfRow[row];
            return g >= 0 && !string.IsNullOrEmpty(Groups[g].Header) ? g : -1;
        }

        internal int HeaderCount
        {
            get
            {
                int n = 0;
                foreach (SectionRowGroup g in Groups) if (!string.IsNullOrEmpty(g.Header)) n++;
                return n;
            }
        }
    }

    /// <summary>
    /// The Recordings table's section headers (design-mission-profile.md 4.9): rows of one
    /// vessel block are grouped under the Profile's sections. A group boundary is an instant
    /// that is BOTH a phase edge of the row's line and a row boundary, within
    /// <see cref="EdgeToleranceSeconds"/>: the coarsest cutting the two
    /// agree on, never the union. No row is split and no header repeats inside a row. A
    /// group's header lists its sections first to last (`Kerbin orbit - Transfer to Minmus`).
    /// Pure and Unity-free.
    /// </summary>
    internal static class RecordingSectionGrouping
    {
        internal const string HeaderSeparator = " - ";

        /// <summary>A phase edge and a row boundary this close are one instant (burn cuts sit
        /// 1.0 s from their Profile edge, design 4.9).</summary>
        internal const double EdgeToleranceSeconds = 2.0;

        /// <summary>
        /// Groups a block's rows, given in DRAWN order. Groups are cut on the rows in time
        /// order; a drawn order that keeps every group together (the default launch-time sort,
        /// either direction) shows the headers, any other order shows none. Pure.
        /// </summary>
        internal static SectionRowGrouping Group(IReadOnlyList<SectionGroupRow> rows)
        {
            var result = new SectionRowGrouping();
            int n = rows?.Count ?? 0;
            result.GroupOfRow = new int[n];
            for (int i = 0; i < n; i++) result.GroupOfRow[i] = -1;
            if (n == 0)
            {
                result.Reason = SectionRowGrouping.ReasonNoSections;
                return result;
            }

            var order = new List<int>(n);
            for (int i = 0; i < n; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                int c = rows[a].StartUT.CompareTo(rows[b].StartUT);
                if (c != 0) return c;
                c = rows[a].EndUT.CompareTo(rows[b].EndUT);
                return c != 0 ? c : a.CompareTo(b);
            });

            // Each row is compared with the open group's row that reaches furthest in time, not
            // with the row just before it: a row wholly inside another (two recordings of one
            // line flown at once) must not move the boundary the next row is judged against.
            SectionRowGroup current = null;
            int reach = -1;
            foreach (int i in order)
            {
                if (!HasSections(rows[i]))
                {
                    current = null;
                    reach = -1;
                    continue;
                }
                if (current == null || reach < 0 || IsGroupBoundary(rows[reach], rows[i]))
                {
                    current = new SectionRowGroup();
                    result.Groups.Add(current);
                    reach = i;
                }
                current.Rows.Add(i);
                result.GroupOfRow[i] = result.Groups.Count - 1;
                if (rows[i].EndUT > rows[reach].EndUT) reach = i;
            }

            foreach (SectionRowGroup g in result.Groups)
            {
                CollectSections(rows, g);
                g.Header = HeaderOf(g.Sections);
            }

            if (result.Groups.Count == 0)
            {
                result.Reason = SectionRowGrouping.ReasonNoSections;
                return result;
            }
            if (!EachGroupContiguous(result.GroupOfRow))
            {
                result.Reason = SectionRowGrouping.ReasonOrderSplitsGroup;
                return result;
            }
            result.HeadersShown = true;
            return result;
        }

        private static bool HasSections(SectionGroupRow r)
            => r.Slice != null && r.Slice.HasSections;

        /// <summary>
        /// True when the boundary between two rows (in time order, both with sections) starts
        /// a new group: the rows read different lines, or a phase edge of their line lies
        /// within the tolerance of the row boundary. <paramref name="earlier"/> is the open
        /// group's row that reaches furthest in time (only its end and line are read). Rows
        /// that meet or leave a gap have one boundary, the span from the first's end to the
        /// second's start (widened by the tolerance on both sides). Rows that overlap (two
        /// recordings of one line flown at once) have no span between them: the boundary is
        /// the second's start, and also the first's end when the first ends inside the second;
        /// never the first's end when the second lies wholly inside the first. Pure.
        /// </summary>
        internal static bool IsGroupBoundary(SectionGroupRow earlier, SectionGroupRow later)
        {
            if (!HasSections(earlier) || !HasSections(later)) return true;
            if (!string.Equals(earlier.Slice.LineId, later.Slice.LineId, StringComparison.Ordinal)) return true;
            double tol = EdgeToleranceSeconds;
            IReadOnlyList<RecordingSection> line = later.Slice.LineSections;
            double e = earlier.EndUT, s = later.StartUT;
            if (s >= e - tol)
                return HasPhaseEdgeIn(line, Math.Min(e, s) - tol, Math.Max(e, s) + tol);
            if (HasPhaseEdgeIn(line, s - tol, s + tol)) return true;
            return e <= later.EndUT && HasPhaseEdgeIn(line, e - tol, e + tol);
        }

        /// <summary>Whether an interior phase edge of a line (a section's start after the
        /// first, or end before the last) falls in <c>[lo, hi]</c>. Pure.</summary>
        internal static bool HasPhaseEdgeIn(IReadOnlyList<RecordingSection> sections, double lo, double hi)
        {
            if (sections == null) return false;
            for (int k = 0; k < sections.Count; k++)
            {
                if (k > 0 && sections[k].StartUT >= lo && sections[k].StartUT <= hi) return true;
                if (k < sections.Count - 1 && sections[k].EndUT >= lo && sections[k].EndUT <= hi) return true;
            }
            return false;
        }

        private static void CollectSections(IReadOnlyList<SectionGroupRow> rows, SectionRowGroup g)
        {
            var seen = new HashSet<RecordingSection>();
            foreach (int i in g.Rows)
                foreach (RecordingSection s in rows[i].Slice.Sections)
                    if (s != null && seen.Add(s)) g.Sections.Add(s);
            g.Sections.Sort((a, b) =>
            {
                int c = a.StartUT.CompareTo(b.StartUT);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
        }

        /// <summary>The header of a group's sections, first to last; adjacent equal labels
        /// read once. Null for no section. Pure.</summary>
        internal static string HeaderOf(IReadOnlyList<RecordingSection> sections)
        {
            if (sections == null || sections.Count == 0) return null;
            var sb = new StringBuilder();
            string last = null;
            foreach (RecordingSection s in sections)
            {
                string label = string.IsNullOrEmpty(s.Label) ? "In space" : s.Label;
                if (string.Equals(label, last, StringComparison.Ordinal)) continue;
                if (sb.Length > 0) sb.Append(HeaderSeparator);
                sb.Append(label);
                last = label;
            }
            return sb.ToString();
        }

        // Every group's rows sit together in drawn order (rows with no group may sit between
        // groups but never inside one).
        private static bool EachGroupContiguous(int[] groupOfRow)
        {
            var closed = new HashSet<int>();
            int open = -1;
            for (int i = 0; i < groupOfRow.Length; i++)
            {
                int g = groupOfRow[i];
                if (g == open) continue;
                if (g >= 0 && closed.Contains(g)) return false;
                if (open >= 0) closed.Add(open);
                open = g;
            }
            return true;
        }
    }
}
