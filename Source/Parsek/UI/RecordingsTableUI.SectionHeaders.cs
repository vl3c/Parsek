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
        // Also the tree builder of the flight map's and the Tracking Station's own caches
        // (docs/dev/design-map-lines-by-section.md 2.1).
        internal static RecordingSectionMap BuildSectionMap(string treeId)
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

        // The members of the run being planned, refilled per run: a cache hit in
        // GetBlockSectionGrouping then allocates nothing (a rebuild copies the members).
        private readonly List<int> sectionRunScratch = new List<int>();

        /// <summary>Fills <paramref name="members"/> with the members of the flattened run that
        /// starts at <paramref name="start"/>: the consecutive single-row blocks carrying its
        /// <c>SectionRunKey</c>, in drawn order.</summary>
        internal static void SectionRunMembers(List<GroupDisplayBlock> blocks, int start, List<int> members)
        {
            members.Clear();
            if (blocks == null || start < 0 || start >= blocks.Count) return;
            string run = blocks[start].SectionRunKey;
            for (int i = start; i < blocks.Count; i++)
            {
                GroupDisplayBlock b = blocks[i];
                if (b.Members == null || b.Members.Count != 1
                    || !string.Equals(b.SectionRunKey, run, StringComparison.Ordinal))
                    break;
                members.Add(b.Members[0]);
            }
        }

        /// <summary>One drawn slot of a container (a block's member row, or a mission folder's
        /// display block) for <see cref="PlanSectionLayout"/>.</summary>
        internal struct SectionLayoutSlot
        {
            /// <summary>Whether the slot draws anything (a hidden row draws nothing).</summary>
            public bool Visible;
            /// <summary>The key of the slot's group when that group's header is drawn, unique
            /// within the container; -1 when the slot is under no drawn header.</summary>
            public int Group;
            /// <summary>The group's header text (set when <see cref="Group"/> is not -1).</summary>
            public string Header;
        }

        /// <summary>Where one slot draws relative to the section headers.</summary>
        internal struct SectionLayoutStep
        {
            /// <summary>Non-null: draw this header row before the slot, at the container's own
            /// level.</summary>
            public string Header;
            /// <summary>The header takes the corner connector (else the tee).</summary>
            public bool HeaderIsLast;
            /// <summary>The slot's row draws one tree level deeper, under its header.</summary>
            public bool Nested;
            /// <summary>The slot's row takes the corner connector at its own level.</summary>
            public bool RowIsLast;
        }

        /// <summary>The slot of row <paramref name="row"/> of <paramref name="grouping"/>; its
        /// group key is offset by <paramref name="keyBase"/> so several runs in one container
        /// never share a key. Pure.</summary>
        internal static SectionLayoutSlot SectionSlotOf(SectionRowGrouping grouping, int row, bool visible, int keyBase)
        {
            int g = grouping != null ? grouping.HeadedGroupOf(row) : -1;
            return new SectionLayoutSlot
            {
                Visible = visible,
                Group = g < 0 ? -1 : keyBase + g,
                Header = g < 0 ? null : grouping.Groups[g].Header,
            };
        }

        /// <summary>
        /// The section-header layout of one container's slots in drawn order (design
        /// mission-profile 4.9). A row under a drawn header sits one level deeper than the
        /// header, which keeps the rows' former place; any other slot stays where it was, so a
        /// row with no sections and every later sibling read as the header's siblings, never as
        /// part of the last group. A header is drawn before the first VISIBLE slot of its group
        /// (adjacency over visible slots, so a group whose rows are all hidden draws no header).
        /// Within a group the last visible row takes the corner; at the container's level the
        /// last visible item (a header or an unheaded slot) takes it unless
        /// <paramref name="itemsFollow"/> (later siblings drawn after the slots). With no headed
        /// slot the result is exactly the table's plain connectors. Pure.
        /// </summary>
        internal static SectionLayoutStep[] PlanSectionLayout(IReadOnlyList<SectionLayoutSlot> slots, bool itemsFollow)
        {
            int n = slots?.Count ?? 0;
            var steps = new SectionLayoutStep[n];
            int lastLevelItem = -1, previousGroup = -1;
            for (int i = 0; i < n; i++)
            {
                SectionLayoutSlot slot = slots[i];
                steps[i].Nested = slot.Group >= 0;
                if (!slot.Visible) continue;
                if (slot.Group >= 0 && slot.Group != previousGroup)
                    steps[i].Header = slot.Header ?? "";
                if (slot.Group < 0 || steps[i].Header != null) lastLevelItem = i;
                previousGroup = slot.Group;
            }
            int nextGroup = int.MinValue;
            for (int i = n - 1; i >= 0; i--)
            {
                SectionLayoutSlot slot = slots[i];
                if (!slot.Visible) continue;
                bool levelLast = i == lastLevelItem && !itemsFollow;
                steps[i].RowIsLast = slot.Group >= 0 ? slot.Group != nextGroup : levelLast;
                steps[i].HeaderIsLast = steps[i].Header != null && levelLast;
                nextGroup = slot.Group;
            }
            return steps;
        }

        /// <summary>
        /// The section layout of a mission folder's display blocks: the launched vessel's
        /// flattened run(s) take their grouping's headers, every other block is unheaded. Null
        /// when no slot sits under a drawn header (the folder then draws exactly as without
        /// headers), so a folder with no headers allocates nothing here.
        /// </summary>
        private SectionLayoutStep[] PlanFolderSectionLayout(List<GroupDisplayBlock> blocks,
            IReadOnlyList<Recording> committed, IReadOnlyList<RecordingSupersedeRelation> supersedes,
            bool itemsFollow)
        {
            if (blocks == null) return null;
            SectionLayoutSlot[] slots = null;
            string runKey = null;
            SectionRowGrouping run = null;
            int runRow = 0, keyBase = 0, nextKeyBase = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                GroupDisplayBlock block = blocks[i];
                SectionLayoutSlot slot = default(SectionLayoutSlot);
                slot.Group = -1;
                if (block.Members != null && block.Members.Count == 1 && !string.IsNullOrEmpty(block.SectionRunKey))
                {
                    if (!string.Equals(block.SectionRunKey, runKey, StringComparison.Ordinal))
                    {
                        runKey = block.SectionRunKey;
                        SectionRunMembers(blocks, i, sectionRunScratch);
                        run = GetBlockSectionGrouping(runKey, sectionRunScratch, committed);
                        runRow = 0;
                        keyBase = nextKeyBase;
                        nextKeyBase += run != null ? run.Groups.Count : 0;
                    }
                    slot = SectionSlotOf(run, runRow, false, keyBase);
                    runRow++;
                }
                else
                {
                    runKey = null;
                }
                if (slot.Group >= 0 && slots == null)
                {
                    slots = new SectionLayoutSlot[blocks.Count];
                    for (int j = 0; j < i; j++)
                        slots[j] = new SectionLayoutSlot
                        {
                            Visible = DisplayBlockRendersAnything(blocks[j], committed, supersedes),
                            Group = -1,
                        };
                }
                if (slots != null)
                {
                    slot.Visible = DisplayBlockRendersAnything(block, committed, supersedes);
                    slots[i] = slot;
                }
            }
            return slots == null ? null : PlanSectionLayout(slots, itemsFollow);
        }

        /// <summary>The section layout of a chain or grouped block's member rows (nothing is
        /// drawn after them inside the block). Null when no header is shown.</summary>
        private static SectionLayoutStep[] PlanBlockSectionLayout(SectionRowGrouping grouping, List<int> members,
            IReadOnlyList<Recording> committed, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (grouping == null || !grouping.HeadersShown || members == null) return null;
            var slots = new SectionLayoutSlot[members.Count];
            for (int m = 0; m < members.Count; m++)
                slots[m] = SectionSlotOf(grouping, m, IsRowVisible(committed[members[m]], supersedes), 0);
            return PlanSectionLayout(slots, itemsFollow: false);
        }

        // One header row in the table's row style: blank Enable and # cells, then the header in
        // the Name column at the container's own level (the indent and connector its rows had
        // before they moved one level in under it), in the table's bold header weight. No
        // tooltip, no control: it is text between the rows.
        private void DrawSectionHeaderRow(string header, float indentPx, bool isLast)
        {
            EnsureSectionHeaderStyles();
            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            GUILayout.Label("", sectionHeaderToggleSlot, GUILayout.Width(ColW_Enable));
            GUILayout.Label("", indexRowStyle, GUILayout.Width(ColW_Index));
            GUILayout.Space(NameColumnLeadGap);
            if (indentPx > 0f) GUILayout.Space(indentPx);
            GUILayout.Label(TreeConnector(isLast) + TreeCaret.InlineEmptySlot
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
