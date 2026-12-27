using System;
using System.Collections.Generic;

namespace Parsek
{
    // The tab's folder tree, kept between passes.
    internal partial class RecordingsTableUI
    {
        private readonly TreeModel treeModel = new TreeModel();

        /// <summary>
        /// What the tab lists and in which order: the folder and chain maps, the sorted root items
        /// and, for each folder asked for, its members and display blocks. IMGUI draws the tab at
        /// least twice a frame, so <see cref="RefreshTree"/> works it out again only when one of its
        /// inputs differs from the last pass. The drawing code only reads what it gets from here.
        /// </summary>
        internal sealed class TreeModel
        {
            /// <summary>One folder of the kept tree.</summary>
            internal sealed class Folder
            {
                /// <summary>Every recording under the folder, subfolders included.</summary>
                internal HashSet<int> Descendants;
                /// <summary>What the folder's Loop toggle reads and writes.</summary>
                internal IEnumerable<int> LoopScope;
                /// <summary>Null for a folder with no recording of its own.</summary>
                internal List<GroupDisplayBlock> Blocks;
                internal List<int> AbsorbedRootMembers;
                /// <summary>Key and subject of the folder's shown-once Rewind / Forward log line.</summary>
                internal string TimeTargetKey, TimeTargetSubject;
                /// <summary>See <see cref="FolderHeaderLabel"/>.</summary>
                internal string HeaderLabel, HeaderParent, HeaderArrow;
            }

            internal readonly InputSnapshot Inputs = new InputSnapshot();
            internal readonly Dictionary<string, Folder> Folders =
                new Dictionary<string, Folder>(StringComparer.Ordinal);
            internal readonly List<RootDrawItem> RootItems = new List<RootDrawItem>();
            internal bool Built;
            internal Dictionary<string, List<int>> FolderRecordings, Chains;
            internal Dictionary<string, List<string>> FolderChildren;
        }

        /// <summary>Brings the tree up to date; true when it was built again.</summary>
        internal static bool RefreshTree(TreeModel tree, IReadOnlyList<Recording> committed, int[] sortedIndices,
            SortColumn column, bool ascending, double now, double? filterMinUT, double? filterMaxUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            ReadInputs(tree.Inputs, committed, sortedIndices, column, ascending, now, filterMinUT, filterMaxUT,
                supersedes, retirements);
            if (!tree.Inputs.End() && tree.Built) return false;

            tree.Built = false;
            tree.Folders.Clear();
            tree.RootItems.Clear();
            BuildGroupTreeData(committed, sortedIndices,
                out Dictionary<string, List<int>> folderRecordings,
                out Dictionary<string, List<int>> chains,
                out Dictionary<string, List<string>> folderChildren,
                out List<string> rootFolders, out HashSet<string> rootChainIds, supersedes, retirements);
            tree.FolderRecordings = folderRecordings;
            tree.Chains = chains;
            tree.FolderChildren = folderChildren;
            BuildRootItems(tree, committed, sortedIndices, column, ascending, now, filterMinUT, filterMaxUT,
                supersedes, retirements, rootFolders, rootChainIds);
            tree.Built = true;
            return true;
        }

        /// <summary>The kept parts of one folder, worked out at the first ask.</summary>
        internal TreeModel.Folder GetFolder(TreeModel tree, string groupName, IReadOnlyList<Recording> committed)
        {
            if (tree.Folders.TryGetValue(groupName, out TreeModel.Folder folder) && folder.LoopScope != null)
                return folder;
            folder = folder ?? AddFolder(tree, groupName);
            folder.Blocks = ResolveFolderDisplayBlocks(groupName, committed, tree.FolderRecordings, tree.Chains,
                out List<int> absorbed);
            folder.AbsorbedRootMembers = absorbed;
            folder.LoopScope = ResolveGroupLoopScope(folder.Descendants, absorbed);
            return folder;
        }

        private static TreeModel.Folder AddFolder(TreeModel tree, string groupName)
        {
            var folder = new TreeModel.Folder
            {
                Descendants = new HashSet<int>(),
                TimeTargetKey = "group:" + groupName,
                TimeTargetSubject = $"Group '{groupName}'",
            };
            CollectDescendantRecordings(groupName, tree.FolderRecordings, tree.FolderChildren, folder.Descendants);
            tree.Folders[groupName] = folder;
            return folder;
        }

        // Everything the build below and ResolveFolderDisplayBlocks read. A new read there
        // needs its line here, or the tab keeps an old tree (RecordingsTreeModelTests).
        private static void ReadInputs(InputSnapshot inputs, IReadOnlyList<Recording> committed, int[] sortedIndices,
            SortColumn column, bool ascending, double now, double? filterMinUT, double? filterMaxUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            inputs.Begin();
            inputs.Same(sortedIndices);
            inputs.Number((long)column);
            inputs.Flag(ascending);
            inputs.Number(filterMinUT ?? double.NaN);
            inputs.Number(filterMaxUT ?? double.NaN);
            // The retired set is itself kept under these two.
            inputs.Number((long)RecordingStore.StateVersion);
            inputs.Number((long)EffectiveState.CurrentSupersedeStateVersion());

            inputs.Number((long)(supersedes?.Count ?? -1));
            for (int i = 0; supersedes != null && i < supersedes.Count; i++)
            {
                inputs.Text(supersedes[i]?.OldRecordingId);
                inputs.Text(supersedes[i]?.NewRecordingId);
            }
            inputs.Number((long)(retirements?.Count ?? -1));
            for (int i = 0; retirements != null && i < retirements.Count; i++)
                inputs.Text(retirements[i]?.RecordingId);

            foreach (KeyValuePair<string, string> parent in GroupHierarchyStore.groupParents)
            {
                inputs.Text(parent.Key);
                inputs.Text(parent.Value);
            }

            inputs.Number((long)committed.Count);
            for (int i = 0; i < committed.Count; i++)
                ReadRecording(inputs, committed[i], column, now);

            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            inputs.Number((long)trees.Count);
            for (int i = 0; i < trees.Count; i++)
            {
                inputs.Text(trees[i]?.AutoGeneratedRootGroupName);
                Recording root = ResolveTreeRootRecording(trees[i]);
                inputs.Text(root?.TreeId);
                inputs.Text(root?.ChainId);
                inputs.Number((long)(root?.VesselPersistentId ?? 0));
            }
        }

        private static void ReadRecording(InputSnapshot inputs, Recording rec, SortColumn column, double now)
        {
            inputs.Text(rec.RecordingId);
            inputs.Text(rec.VesselName);
            inputs.Text(rec.LaunchSiteName);
            inputs.Text(rec.TreeId);
            inputs.Text(rec.ChainId);
            inputs.Number((long)rec.ChainIndex);
            inputs.Text(rec.ParentAnchorRecordingId);
            inputs.Text(rec.ProvisionalForRpId);
            inputs.Number((long)rec.VesselPersistentId);
            inputs.Flag(rec.IsDebris);
            inputs.Number(rec.StartUT);
            inputs.Number(rec.EndUT);
            // The Status order is the one input that moves with the clock.
            inputs.Number(column == SortColumn.Status ? GetStatusOrder(rec, now) : -1L);
            List<string> groups = rec.RecordingGroups;
            int count = groups?.Count ?? 0;
            inputs.Number((long)count);
            for (int g = 0; g < count; g++)
                inputs.Text(groups[g]);
        }

        private static void BuildRootItems(TreeModel tree, IReadOnlyList<Recording> committed, int[] sortedIndices,
            SortColumn column, bool ascending, double now, double? filterMinUT, double? filterMaxUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements,
            List<string> rootFolders, HashSet<string> rootChainIds)
        {
            bool filtered = filterMinUT.HasValue || filterMaxUT.HasValue;
            for (int g = 0; g < rootFolders.Count; g++)
            {
                HashSet<int> desc = AddFolder(tree, rootFolders[g]).Descendants;

                // Group filter: skip if no descendant overlaps the time range
                if (filtered && !TimeRangeFilterLogic.DoesAnyRecordingOverlapRange(
                        committed, desc, filterMinUT, filterMaxUT))
                    continue;

                tree.RootItems.Add(new RootDrawItem
                {
                    SortKey = GetGroupSortKey(desc, committed, column, now),
                    SortName = GetGroupSortName(rootFolders[g], desc, committed, column),
                    ItemType = RootItemType.Group,
                    GroupName = rootFolders[g],
                    RecIdx = -1
                });
            }

            var seenChains = new HashSet<string>();
            for (int row = 0; row < sortedIndices.Length; row++)
            {
                int ri = sortedIndices[row];
                Recording rec = committed[ri];
                if (IsInactiveForDisplay(rec, supersedes, retirements)) continue;
                // Skip recordings that belong to groups (drawn inside group trees)
                if (rec.RecordingGroups != null && rec.RecordingGroups.Count > 0) continue;

                if (!string.IsNullOrEmpty(rec.ChainId) && rootChainIds.Contains(rec.ChainId))
                {
                    if (!seenChains.Add(rec.ChainId)) continue;
                    List<int> members = tree.Chains[rec.ChainId];

                    // Chain filter: show entire chain if any segment overlaps
                    if (filtered && !TimeRangeFilterLogic.DoesAnyRecordingOverlapRange(
                            committed, members, filterMinUT, filterMaxUT))
                        continue;

                    Recording firstRec = members.Count > 0 ? committed[members[0]] : null;
                    tree.RootItems.Add(new RootDrawItem
                    {
                        SortKey = GetChainSortKey(members, committed, column, now),
                        SortName = column == SortColumn.LaunchSite
                            ? (firstRec?.LaunchSiteName ?? "")
                            : (firstRec != null ? firstRec.VesselName : ""),
                        ItemType = RootItemType.Chain,
                        ChainId = rec.ChainId,
                        RecIdx = -1
                    });
                }
                else if (string.IsNullOrEmpty(rec.ChainId))
                {
                    if (filtered && !TimeRangeFilterLogic.DoesRecordingOverlapRange(
                            rec.StartUT, rec.EndUT, filterMinUT, filterMaxUT))
                        continue;

                    tree.RootItems.Add(new RootDrawItem
                    {
                        SortKey = GetRecordingSortKey(rec, column, now, row),
                        SortName = column == SortColumn.LaunchSite
                            ? (rec.LaunchSiteName ?? "")
                            : (string.IsNullOrEmpty(rec.VesselName) ? "Untitled" : rec.VesselName),
                        ItemType = RootItemType.Recording,
                        RecIdx = ri
                    });
                }
            }

            tree.RootItems.Sort((a, b) =>
                CompareRootItemsForSort(
                    a.ItemType == RootItemType.Group, a.GroupName, a.SortName, a.SortKey,
                    b.ItemType == RootItemType.Group, b.GroupName, b.SortName, b.SortKey,
                    column, ascending));
        }

        /// <summary>The folder row's name text. The name and the count stay as long as the kept tree
        /// does; the arrow and the parent it is drawn under may not.</summary>
        internal static string FolderHeaderLabel(TreeModel.Folder folder, string groupName,
            string parentGroupName, string arrow)
        {
            if (folder.HeaderLabel == null || folder.HeaderParent != parentGroupName || folder.HeaderArrow != arrow)
            {
                folder.HeaderParent = parentGroupName;
                folder.HeaderArrow = arrow;
                folder.HeaderLabel = BuildGroupHeaderLabel(arrow,
                    FolderLabels.DisplayLabelUnderParent(groupName, parentGroupName), folder.Descendants.Count);
            }
            return folder.HeaderLabel;
        }
    }
}
