using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // The Mission Profile section headers inside a vessel's block (docs/dev/design-mission-profile.md
    // 4.9): derived at draw time from the shared recording-to-sections lookup, stored nowhere.
    internal partial class RecordingsTableUI
    {
        // The lookup's cache: one tree's plans built on its first question after an
        // invalidation, then dictionary reads. Built lazily so a table that never expands a
        // block builds no plan.
        private RecordingSectionCache sectionCache;

        private sealed class BlockSectionEntry
        {
            internal int[] Members;
            internal SectionRowGrouping Grouping;
        }

        // Per block key (a chain block, a grouped block, or a mission folder's flattened run):
        // the grouping of its rows in their drawn order. Dropped with the lookup's cache; an
        // entry whose member order changed (a sort) is rebuilt.
        private readonly Dictionary<string, BlockSectionEntry> blockSectionGroupings =
            new Dictionary<string, BlockSectionEntry>(StringComparer.Ordinal);

        private const int BlockSectionGroupingsCap = 512;

        private GUIStyle sectionHeaderLabel;
        private GUIStyle sectionHeaderLabelSource;
        private GUIStyle sectionHeaderToggleSlot;
        private GUIStyle sectionHeaderToggleSlotSource;

        internal static RecordingSectionCacheKey CurrentSectionCacheKey()
            => new RecordingSectionCacheKey(RecordingStore.StateVersion,
                EffectiveState.CurrentSupersedeStateVersion(), DisplayNames.Version);

        // One committed tree's answers: the Profile window's own request with the whole tree as
        // the mission, null when the tree is not committed (the cache answers tree-not-committed).
        private static RecordingSectionMap BuildSectionMap(string treeId)
        {
            MissionProfileRequest req = StructureListWindowUI.BuildSectionRequest(treeId);
            return req == null ? null : RecordingSections.BuildForTree(req);
        }

        /// <summary>
        /// The section grouping of one block's rows (members in drawn order), from the cache when
        /// neither the lookup's key nor the drawn order moved. A rebuild logs one Verbose line.
        /// </summary>
        private SectionRowGrouping GetBlockSectionGrouping(string blockKey, IReadOnlyList<int> members,
            IReadOnlyList<Recording> committed)
        {
            if (sectionCache == null)
                sectionCache = new RecordingSectionCache(BuildSectionMap);
            if (sectionCache.Sync(CurrentSectionCacheKey()))
                blockSectionGroupings.Clear();

            string key = blockKey ?? "";
            if (blockSectionGroupings.TryGetValue(key, out BlockSectionEntry entry)
                && SameMembers(entry.Members, members))
                return entry.Grouping;

            SectionRowGrouping grouping = BuildBlockSectionGrouping(members, committed, sectionCache.ForRecording);
            if (blockSectionGroupings.Count >= BlockSectionGroupingsCap)
                blockSectionGroupings.Clear();
            var copy = new int[members?.Count ?? 0];
            for (int i = 0; i < copy.Length; i++) copy[i] = members[i];
            blockSectionGroupings[key] = new BlockSectionEntry { Members = copy, Grouping = grouping };
            ParsekLog.Verbose("UI", FormatSectionGroupingLog(key, copy.Length, grouping));
            return grouping;
        }

        /// <summary>
        /// The grouping of a block's rows: each row's slice from <paramref name="findSlice"/>
        /// (tree id, recording id), grouped by the 4.9 rule. Pure apart from the lookup it is
        /// handed, so a test drives it with the table's own block builder.
        /// </summary>
        internal static SectionRowGrouping BuildBlockSectionGrouping(IReadOnlyList<int> members,
            IReadOnlyList<Recording> committed, Func<string, string, RecordingSectionSlice> findSlice)
        {
            var rows = new List<SectionGroupRow>(members?.Count ?? 0);
            if (members != null && committed != null)
            {
                for (int m = 0; m < members.Count; m++)
                {
                    int ri = members[m];
                    Recording rec = ri >= 0 && ri < committed.Count ? committed[ri] : null;
                    if (rec == null)
                    {
                        rows.Add(new SectionGroupRow(null, double.NaN, double.NaN, null));
                        continue;
                    }
                    RecordingSectionSlice slice = findSlice != null && !rec.IsDebris
                        ? findSlice(rec.TreeId, rec.RecordingId) : null;
                    rows.Add(new SectionGroupRow(rec.RecordingId, rec.StartUT, rec.EndUT, slice));
                }
            }
            return RecordingSectionGrouping.Group(rows);
        }

        internal static string FormatSectionGroupingLog(string blockKey, int rows, SectionRowGrouping g)
        {
            var headers = new StringBuilder();
            if (g != null && g.HeadersShown)
            {
                foreach (SectionRowGroup grp in g.Groups)
                {
                    if (headers.Length > 0) headers.Append(" | ");
                    headers.Append(grp.Header).Append(" x").Append(grp.Rows.Count.ToString(CultureInfo.InvariantCulture));
                }
            }
            return string.Format(CultureInfo.InvariantCulture,
                "Recordings section headers rebuilt: block='{0}' rows={1} groups={2} headers={3} shown={4} reason={5} [{6}]",
                blockKey, rows, g?.Groups.Count ?? 0, g != null && g.HeadersShown ? g.HeaderCount : 0,
                g != null && g.HeadersShown ? "true" : "false", g?.Reason ?? "-", headers.ToString());
        }

        private static bool SameMembers(int[] cached, IReadOnlyList<int> members)
        {
            int n = members?.Count ?? 0;
            if (cached == null || cached.Length != n) return false;
            for (int i = 0; i < n; i++)
                if (cached[i] != members[i]) return false;
            return true;
        }

        /// <summary>The members of the flattened run that starts at <paramref name="start"/>:
        /// the consecutive single-row blocks carrying its <c>SectionRunKey</c>, in drawn order.</summary>
        internal static List<int> SectionRunMembers(List<GroupDisplayBlock> blocks, int start)
        {
            var members = new List<int>();
            if (blocks == null || start < 0 || start >= blocks.Count) return members;
            string run = blocks[start].SectionRunKey;
            for (int i = start; i < blocks.Count; i++)
            {
                GroupDisplayBlock b = blocks[i];
                if (b.Members == null || b.Members.Count != 1
                    || !string.Equals(b.SectionRunKey, run, StringComparison.Ordinal))
                    break;
                members.Add(b.Members[0]);
            }
            return members;
        }

        /// <summary>
        /// Draws the section header that belongs before the drawn row <paramref name="row"/> of a
        /// block, when its group differs from the last drawn row's; returns the group now open
        /// (-1 for a row no plan covers).
        /// </summary>
        private int DrawSectionHeaderIfNew(SectionRowGrouping grouping, int row, int lastDrawnGroup, float indentPx)
        {
            if (grouping == null || !grouping.HeadersShown || row < 0 || row >= grouping.GroupOfRow.Length)
                return -1;
            string header = grouping.HeaderBefore(row, lastDrawnGroup);
            if (header != null)
                DrawSectionHeaderRow(header, indentPx);
            return grouping.GroupOfRow[row];
        }

        // One header row in the table's row style: blank Enable and # cells, then the header in
        // the Name column at the rows' own indent and connector, in the table's bold header
        // weight. No tooltip, no control: it is text between the rows.
        private void DrawSectionHeaderRow(string header, float indentPx)
        {
            EnsureSectionHeaderStyles();
            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            GUILayout.Label("", sectionHeaderToggleSlot, GUILayout.Width(ColW_Enable));
            GUILayout.Label("", indexRowStyle, GUILayout.Width(ColW_Index));
            GUILayout.Space(NameColumnLeadGap);
            if (indentPx > 0f) GUILayout.Space(indentPx);
            GUILayout.Label(TreeConnector(false) + TreeCaret.InlineEmptySlot
                    + MissionPresentation.EscapeRichText(header),
                sectionHeaderLabel, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            // The cross-link scroll steps one row pitch per drawn row; a header is one more.
            renderedRowCounter++;
        }

        private void EnsureSectionHeaderStyles()
        {
            GUIStyle label = GUI.skin.label;
            if (sectionHeaderLabel == null || !ReferenceEquals(sectionHeaderLabelSource, label))
            {
                sectionHeaderLabel = TreeCaret.RichTextCopy(label);
                sectionHeaderLabel.fontStyle = FontStyle.Bold;
                sectionHeaderLabel.wordWrap = false;
                sectionHeaderLabelSource = label;
            }
            GUIStyle toggle = GUI.skin.toggle;
            if (sectionHeaderToggleSlot == null || !ReferenceEquals(sectionHeaderToggleSlotSource, toggle))
            {
                // The Enable cell's footprint without the checkbox: a label with the toggle's
                // margins, so the header's Name text lines up with the rows'.
                sectionHeaderToggleSlot = new GUIStyle(label)
                {
                    margin = new RectOffset(toggle.margin.left, toggle.margin.right,
                        toggle.margin.top, toggle.margin.bottom),
                };
                sectionHeaderToggleSlotSource = toggle;
            }
        }
    }
}
