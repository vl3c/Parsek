using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Static store for recording group hierarchy and visibility state.
    /// Extracted from ParsekScenario — pure UI grouping/persistence with
    /// zero coupling to crew, resources, or game state systems.
    /// </summary>
    internal static class GroupHierarchyStore
    {
        // Group hierarchy: child group name → parent group name
        // Internal for test access; production code should use GroupParents/TryGetGroupParent/HasGroupParent
        internal static Dictionary<string, string> groupParents = new Dictionary<string, string>();

        // Hidden groups: group names hidden from the recordings list when Hide is active
        // Internal for test access; production code should use HiddenGroups/IsGroupHidden/AddHiddenGroup/RemoveHiddenGroup
        internal static HashSet<string> hiddenGroups = new HashSet<string>();

        // Hide toggle state (persisted across scene changes and save/load)
        // Internal for test access; production code should use HideActive property
        internal static bool hideActive = true;

        internal static void ResetForTesting()
        {
            groupParents.Clear();
            hiddenGroups.Clear();
            hideActive = true;
            ClearFolderRegistry();
        }

        /// <summary>Read-only access to group parent mappings.</summary>
        internal static IReadOnlyDictionary<string, string> GroupParents => groupParents;

        /// <summary>Read-only access to hidden group set.</summary>
        internal static IReadOnlyCollection<string> HiddenGroups => hiddenGroups;

        /// <summary>
        /// Whether archived items are actively filtered from the Recordings tab: hidden
        /// groups and archived (<see cref="Recording.Hidden"/>) recordings. Written only by
        /// that tab's Archive header checkbox. The Timeline does not read it: it never lists
        /// archived recordings (see `docs/dev/design-ui-basic-advanced.md` section 4.4).
        /// </summary>
        internal static bool HideActive
        {
            get => hideActive;
            set => hideActive = value;
        }

        /// <summary>Add a group to the hidden set.</summary>
        internal static void AddHiddenGroup(string groupName)
        {
            hiddenGroups.Add(groupName);
        }

        /// <summary>Remove a group from the hidden set.</summary>
        internal static void RemoveHiddenGroup(string groupName)
        {
            hiddenGroups.Remove(groupName);
        }

        /// <summary>Check if a group is hidden.</summary>
        internal static bool IsGroupHidden(string groupName)
        {
            return hiddenGroups.Contains(groupName);
        }

        /// <summary>
        /// Phase 5 of Rewind-to-Staging (design §7.25). Returns <c>false</c>
        /// for system groups (currently only
        /// <see cref="UnfinishedFlightsGroup.GroupName"/>) so manual drag-into
        /// / group-assign attempts silently reject. Returns <c>true</c> for
        /// every user-defined group and every auto-generated tree group.
        /// </summary>
        internal static bool IsDropTargetAllowed(string groupName)
        {
            if (string.IsNullOrEmpty(groupName)) return false;
            return !UnfinishedFlightsGroup.IsSystemGroup(groupName);
        }

        /// <summary>
        /// Phase 5 of Rewind-to-Staging (design §7.30). Returns <c>false</c>
        /// for system groups — the Unfinished Flights row renders without a
        /// hide checkbox because the list is a diagnostic of the player's
        /// unresolved split siblings. Returns <c>true</c> for every
        /// user-defined group and every auto-generated tree group.
        /// </summary>
        internal static bool CanHide(string groupName)
        {
            if (string.IsNullOrEmpty(groupName)) return false;
            return !UnfinishedFlightsGroup.IsSystemGroup(groupName);
        }

        /// <summary>Try to get the parent of a group.</summary>
        internal static bool TryGetGroupParent(string groupName, out string parentName)
        {
            return groupParents.TryGetValue(groupName, out parentName);
        }

        /// <summary>Check if a group has a parent assigned.</summary>
        internal static bool HasGroupParent(string groupName)
        {
            return groupParents.ContainsKey(groupName);
        }

        #region Hierarchy Operations

        /// <summary>
        /// Walks the parent chain from 'startGroup' upward, returns true if 'targetAncestor'
        /// is found (or equals 'startGroup' itself). Used for cycle detection.
        /// Max depth guard protects against corrupted cycles.
        /// </summary>
        internal static bool IsInAncestorChain(string startGroup, string targetAncestor)
        {
            if (string.IsNullOrEmpty(startGroup) || string.IsNullOrEmpty(targetAncestor))
                return false;
            string current = startGroup;
            for (int depth = 0; depth < 100; depth++)
            {
                if (current == targetAncestor) return true;
                if (!groupParents.TryGetValue(current, out string parent))
                    return false;
                current = parent;
            }
            ParsekLog.Warn("GroupHierarchy", $"IsInAncestorChain: max depth reached for group '{startGroup}' — possible cycle");
            return true;
        }

        public static bool SetGroupParent(string childGroup, string parentGroup)
        {
            if (string.IsNullOrEmpty(childGroup)) return false;

            if (parentGroup == null)
            {
                if (groupParents.Remove(childGroup))
                    ParsekLog.Info("GroupHierarchy", $"Group '{childGroup}' moved to root level");
                return true;
            }

            if (IsInAncestorChain(parentGroup, childGroup))
            {
                ParsekLog.Warn("GroupHierarchy", $"SetGroupParent: cannot assign '{childGroup}' to parent '{parentGroup}' — would create cycle");
                return false;
            }

            groupParents[childGroup] = parentGroup;
            ParsekLog.Info("GroupHierarchy", $"Group '{childGroup}' assigned to parent group '{parentGroup}'");
            return true;
        }

        internal static int PruneUnusedHierarchyEntriesFromCommittedRecordings(string reason)
        {
            // [ERS-exempt] reason: this is a cleanup pass for the raw
            // persisted group hierarchy. It must inspect all known committed
            // and pending rows, then explicitly subtract timeline-inactive
            // ids so the hierarchy matches the recordings table's
            // display-effective group membership without losing NotCommitted
            // management rows. Pending rows matter during active-tree restore:
            // the mission tree can be temporarily detached from committed
            // storage while still awaiting its commit.
            var cleanupRecordings = RecordingFileJanitor.BuildKnownRecordingsForCleanup();
            var scenario = ParsekScenario.Instance;
            var timelineInactiveIds = EffectiveState.ComputeTimelineInactiveRecordingIds(
                cleanupRecordings,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingRewindRetirements);

            var liveGroupNames = new HashSet<string>(StringComparer.Ordinal);
            if (cleanupRecordings != null)
            {
                for (int i = 0; i < cleanupRecordings.Count; i++)
                {
                    var rec = cleanupRecordings[i];
                    if (rec == null)
                        continue;
                    if (!string.IsNullOrEmpty(rec.RecordingId)
                        && timelineInactiveIds.ContainsKey(rec.RecordingId))
                        continue;
                    if (rec.RecordingGroups == null)
                        continue;
                    for (int g = 0; g < rec.RecordingGroups.Count; g++)
                    {
                        string groupName = rec.RecordingGroups[g];
                        if (!string.IsNullOrEmpty(groupName))
                            liveGroupNames.Add(groupName);
                    }
                }
            }

            // GC-3: groups of committed trees kept inert stay live, so going back to the
            // Parsek build that wrote them finds their nesting and hidden flags intact.
            InertRecordingTrees.AddGroupNamesTo(liveGroupNames);

            // The same for the folders the saved FOLDERS node lists a recording this build did
            // not load in (an inert tree's member, a newer build's recording).
            var knownRecordingIds = new HashSet<string>(StringComparer.Ordinal);
            if (cleanupRecordings != null)
            {
                for (int i = 0; i < cleanupRecordings.Count; i++)
                {
                    if (cleanupRecordings[i] != null && !string.IsNullOrEmpty(cleanupRecordings[i].RecordingId))
                        knownRecordingIds.Add(cleanupRecordings[i].RecordingId);
                }
            }
            AddRetainedFolderNamesTo(liveGroupNames, knownRecordingIds);

            return PruneUnusedHierarchyEntries(liveGroupNames, reason);
        }

        internal static int PruneUnusedHierarchyEntries(
            IReadOnlyCollection<string> liveGroupNames,
            string reason)
        {
            if ((groupParents == null || groupParents.Count == 0)
                && (hiddenGroups == null || hiddenGroups.Count == 0))
                return 0;

            var keep = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            if (liveGroupNames != null)
            {
                foreach (var groupName in liveGroupNames)
                {
                    if (string.IsNullOrEmpty(groupName))
                        continue;
                    if (keep.Add(groupName))
                        queue.Enqueue(groupName);
                }
            }

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                string parent;
                if (!groupParents.TryGetValue(current, out parent))
                    continue;
                if (string.IsNullOrEmpty(parent))
                    continue;
                if (keep.Add(parent))
                    queue.Enqueue(parent);
            }

            var staleChildren = new List<string>();
            foreach (var kvp in groupParents)
            {
                if (!keep.Contains(kvp.Key) || !keep.Contains(kvp.Value))
                    staleChildren.Add(kvp.Key);
            }

            for (int i = 0; i < staleChildren.Count; i++)
                groupParents.Remove(staleChildren[i]);

            int hiddenRemoved = 0;
            if (hiddenGroups != null && hiddenGroups.Count > 0)
            {
                var staleHidden = new List<string>();
                foreach (var groupName in hiddenGroups)
                {
                    if (!keep.Contains(groupName))
                        staleHidden.Add(groupName);
                }

                for (int i = 0; i < staleHidden.Count; i++)
                {
                    if (hiddenGroups.Remove(staleHidden[i]))
                        hiddenRemoved++;
                }
            }

            int removed = staleChildren.Count + hiddenRemoved;
            if (removed > 0)
            {
                ParsekLog.Info("GroupHierarchy",
                    $"Pruned stale group hierarchy reason={reason ?? "<none>"} " +
                    $"hierarchyEntries={staleChildren.Count} hiddenGroups={hiddenRemoved} " +
                    $"liveGroups={keep.Count}");
            }

            return removed;
        }

        /// <summary>
        /// Removes a group from the hierarchy. Promotes its children to root-level.
        /// </summary>
        public static void RemoveGroupFromHierarchy(string groupName)
        {
            if (string.IsNullOrEmpty(groupName)) return;

            hiddenGroups.Remove(groupName);
            folderIdsByName.Remove(groupName);

            // Find grandparent (null if this group was root-level)
            string grandparent;
            groupParents.TryGetValue(groupName, out grandparent);

            // Remove as child
            groupParents.Remove(groupName);

            // Reparent children to grandparent (or root if no grandparent)
            var toReparent = new List<string>();
            foreach (var kvp in groupParents)
            {
                if (kvp.Value == groupName)
                    toReparent.Add(kvp.Key);
            }
            for (int i = 0; i < toReparent.Count; i++)
            {
                if (grandparent != null)
                    groupParents[toReparent[i]] = grandparent;
                else
                    groupParents.Remove(toReparent[i]);
            }

            string destLabel = grandparent != null ? $"reparented under '{grandparent}'" : "promoted to root";
            ParsekLog.Info("GroupHierarchy", $"Group '{groupName}' removed from hierarchy ({toReparent.Count} sub-groups {destLabel})");
        }

        /// <summary>
        /// Renames a group in the hierarchy (updates both keys and values).
        /// </summary>
        public static void RenameGroupInHierarchy(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName) || oldName == newName)
                return;

            // Update hidden groups
            if (hiddenGroups.Remove(oldName))
                hiddenGroups.Add(newName);

            // The folder keeps its id (rule A: nothing that names the folder by id changes).
            MoveFolderId(oldName, newName);

            int updated = 0;

            // Update as child (key)
            if (groupParents.TryGetValue(oldName, out string parent))
            {
                groupParents.Remove(oldName);
                groupParents[newName] = parent;
                updated++;
            }

            // Update as parent (values)
            var toUpdate = new List<string>();
            foreach (var kvp in groupParents)
            {
                if (kvp.Value == oldName)
                    toUpdate.Add(kvp.Key);
            }
            for (int i = 0; i < toUpdate.Count; i++)
            {
                groupParents[toUpdate[i]] = newName;
                updated++;
            }

            if (updated > 0)
                ParsekLog.Info("GroupHierarchy", $"RenameGroupInHierarchy: '{oldName}' → '{newName}' ({updated} hierarchy entries updated)");
        }

        #endregion

        #region Serialization

        /// <summary>
        /// Saves the folders (ids, names, nesting, hidden flags, recording ids) into the scenario
        /// ConfigNode as one <c>FOLDERS</c> node, after pruning nesting / hidden entries no
        /// recording names. ParsekScenario.OnSave passes the in-flight tree's recordings and every
        /// tree's auto folder names (<c>ParsekScenario.CollectFolderSaveSources</c>).
        /// </summary>
        internal static void SaveInto(
            ConfigNode node,
            IEnumerable<Recording> extraRecordings = null,
            IEnumerable<string> extraFolderNames = null)
        {
            if (ShouldSkipPruneForActiveReFly())
            {
                ParsekLog.Verbose("GroupHierarchy",
                    "Skipping group hierarchy prune reason=save while Re-Fly session is active");
            }
            else
            {
                PruneUnusedHierarchyEntriesFromCommittedRecordings("save");
            }

            WriteInto(node, extraRecordings, extraFolderNames);
        }

        private static bool ShouldSkipPruneForActiveReFly()
        {
            var scenario = ParsekScenario.Instance;
            var marker = object.ReferenceEquals(null, scenario)
                ? null
                : scenario.ActiveReFlySessionMarker;
            if (marker == null)
                return false;

            var validation = MarkerValidator.Validate(marker);
            if (!validation.Valid)
                return false;

            // Active Re-Fly loads can temporarily detach the committed tree
            // while the pending/active tree still owns its auto-generated
            // groups. Committed-only pruning would treat those groups as stale.
            return true;
        }

        /// <summary>
        /// Load group hierarchy from a ConfigNode.
        /// </summary>
        internal static void LoadGroupHierarchy(ConfigNode node)
        {
            groupParents.Clear();
            ClearFolderRegistry();

            // A save written since folders have ids: FOLDERS is the whole folder state. The
            // GROUP_HIERARCHY read below stays for a save in the older shape reached without the
            // save-wide upgrade (a pre-1.0 save, a node read outside OnLoad).
            ConfigNode foldersNode = node.GetNode(FoldersNodeName);
            if (foldersNode != null)
            {
                LoadHierarchyFromFolders(foldersNode);
                BreakHierarchyCycles();
                return;
            }

            ConfigNode hierarchyNode = node.GetNode("GROUP_HIERARCHY");
            if (hierarchyNode == null)
            {
                ParsekLog.Info("GroupHierarchy", "Loaded 0 group hierarchy entries (no GROUP_HIERARCHY node)");
                return;
            }

            ConfigNode[] entries = hierarchyNode.GetNodes("ENTRY");
            for (int i = 0; i < entries.Length; i++)
            {
                string child = entries[i].GetValue("child");
                string parent = entries[i].GetValue("parent");
                if (!string.IsNullOrEmpty(child) && !string.IsNullOrEmpty(parent))
                {
                    groupParents[child] = parent;
                }
            }

            BreakHierarchyCycles();
            ParsekLog.Info("GroupHierarchy", $"Loaded {groupParents.Count} group hierarchy entries");
        }

        // Post-load validation: detect and break corrupted cycles.
        private static void BreakHierarchyCycles()
        {
            var visited = new HashSet<string>();
            var toRemove = new List<string>();
            foreach (var kvp in groupParents)
            {
                visited.Clear();
                string current = kvp.Key;
                bool hasCycle = false;
                while (groupParents.TryGetValue(current, out string p))
                {
                    if (!visited.Add(current)) { hasCycle = true; break; }
                    current = p;
                }
                if (hasCycle && !toRemove.Contains(kvp.Key))
                    toRemove.Add(kvp.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                groupParents.Remove(toRemove[i]);
                ParsekLog.Warn("GroupHierarchy", $"LoadGroupHierarchy: broke cycle involving group '{toRemove[i]}'");
            }
        }

        internal static void LoadHiddenGroups(ConfigNode node)
        {
            hiddenGroups.Clear();
            hideActive = true;

            ConfigNode foldersNode = node.GetNode(FoldersNodeName);
            if (foldersNode != null)
            {
                LoadHiddenFromFolders(foldersNode);
                return;
            }

            ConfigNode hiddenNode = node.GetNode("HIDDEN_GROUPS");
            if (hiddenNode == null)
            {
                ParsekLog.Info("GroupHierarchy", "Loaded 0 hidden groups (no HIDDEN_GROUPS node)");
                return;
            }

            string[] groups = hiddenNode.GetValues("group");
            if (groups != null)
            {
                for (int i = 0; i < groups.Length; i++)
                {
                    if (!string.IsNullOrEmpty(groups[i]))
                        hiddenGroups.Add(groups[i]);
                }
            }

            // Restore hide toggle state (defaults to true if not saved)
            string hideActiveStr = hiddenNode.GetValue("hideActive");
            if (hideActiveStr != null)
            {
                bool parsed;
                if (bool.TryParse(hideActiveStr, out parsed))
                    hideActive = parsed;
            }
            else
            {
                hideActive = true;
            }

            ParsekLog.Info("GroupHierarchy", $"Loaded {hiddenGroups.Count} hidden groups, hideActive={hideActive}");
        }

        #endregion

        #region Testing Support

        /// <summary>
        /// Resets group hierarchy for testing.
        /// </summary>
        public static void ResetGroupsForTesting()
        {
            groupParents.Clear();
            hiddenGroups.Clear();
            hideActive = true;
            ClearFolderRegistry();
        }

        #endregion

        #region Folder identity and the FOLDERS node

        // Folder identity and the save's FOLDERS node (owner rules 2026-12-07,
        // docs/parsek-missions-design.md section 8). A folder (a Recordings-tab group,
        // including a mission's auto root folder and its " / Debris" and " / Crew" subfolders) has
        // its own stable id and keeps its own list of recording ids, so a recording's save entry
        // holds no folder name and renaming a folder or a mission never edits a recording entry.
        //
        // In memory the working model stays name-keyed (Recording.RecordingGroups,
        // groupParents, hiddenGroups, the trees' auto folder names); folder
        // names are unique, so a name maps to one id here. A rename keeps the id, a new folder gets
        // one the first time it is saved, and a folder nothing names any more is not written.

        internal const string FoldersNodeName = "FOLDERS";
        internal const string FolderNodeName = "FOLDER";
        internal const string FolderIdKey = "id";
        internal const string FolderNameKey = "name";
        internal const string FolderParentKey = "parent";
        internal const string FolderHiddenKey = "hidden";
        internal const string FolderRecordingKey = "rec";
        internal const string FoldersHideActiveKey = "hideActive";

        /// <summary>One <c>FOLDER</c> entry of a save's <c>FOLDERS</c> node.</summary>
        internal sealed class FolderRecord
        {
            internal string Id;
            internal string Name;
            internal string ParentId;
            internal bool Hidden;
            internal readonly List<string> RecordingIds = new List<string>();
        }

        // Folder name -> stable folder id. Internal for test access.
        internal static Dictionary<string, string> folderIdsByName =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Recording id -> folder ids, from the loaded FOLDERS node, for the recordings this build
        // did not load (a tree held inert, a newer build's recording): written back verbatim so
        // nothing a save holds loses its folders. Internal for test access.
        internal static Dictionary<string, List<string>> retainedFolderMembership =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);

        private static void ClearFolderRegistry()
        {
            folderIdsByName.Clear();
            retainedFolderMembership.Clear();
        }

        /// <summary>The folder id of <paramref name="name"/>, minting one when the folder has none yet.</summary>
        internal static string EnsureFolderId(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (folderIdsByName.TryGetValue(name, out string id) && !string.IsNullOrEmpty(id))
                return id;
            id = Guid.NewGuid().ToString("N");
            folderIdsByName[name] = id;
            ParsekLog.Verbose("GroupHierarchy", $"Folder '{name}' given id={id}");
            return id;
        }

        /// <summary>The current name of the folder whose id is <paramref name="id"/>, or null.</summary>
        internal static string FolderNameForId(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (var kvp in folderIdsByName)
            {
                if (string.Equals(kvp.Value, id, StringComparison.Ordinal))
                    return kvp.Key;
            }
            return null;
        }

        /// <summary>
        /// The name a folder id read from a save resolves to: the folder's current name when this
        /// session already knows the id (an in-session load keeps memory's names, so a folder renamed
        /// after the save keeps its new name), else <paramref name="savedName"/>, which is then
        /// registered under that id unless another folder already holds the name.
        /// </summary>
        internal static string ResolveSavedFolderId(string id, string savedName)
        {
            string known = FolderNameForId(id);
            if (known != null)
                return known;
            if (string.IsNullOrEmpty(savedName))
                return null;
            if (!string.IsNullOrEmpty(id) && !folderIdsByName.ContainsKey(savedName))
            {
                folderIdsByName[savedName] = id;
                ParsekLog.Verbose("GroupHierarchy",
                    $"Folder id={id} '{savedName}' registered from the loaded save");
            }
            return savedName;
        }

        // Carries a folder's id across a rename (called from RenameGroupInHierarchy). Never takes
        // the id of another folder: when newName already holds a different id (an inert tree's
        // folder the rename's collision check missed), the registry is left unchanged, so that
        // folder and its retained members keep their id; the renamed recordings then join it.
        private static void MoveFolderId(string oldName, string newName)
        {
            if (!folderIdsByName.TryGetValue(oldName, out string id))
                return;
            if (folderIdsByName.TryGetValue(newName, out string held)
                && !string.IsNullOrEmpty(held)
                && !string.Equals(held, id, StringComparison.Ordinal))
            {
                ParsekLog.Warn("GroupHierarchy",
                    $"Folder id={id} not moved across rename '{oldName}' -> '{newName}': " +
                    $"'{newName}' already holds folder id={held}; registry unchanged");
                return;
            }
            folderIdsByName.Remove(oldName);
            folderIdsByName[newName] = id;
            ParsekLog.Verbose("GroupHierarchy", $"Folder id={id} kept across rename '{oldName}' -> '{newName}'");
        }

        /// <summary>
        /// The names of the folders the retained membership names (the folders of a recording
        /// this build did not load: a tree held inert, a newer build's recording). A rename or a
        /// new folder must not take one of these names, or the folder's id would move to another
        /// folder and the retained recordings would lose their membership at the next save.
        /// Compared case-insensitively, as folder names are.
        /// </summary>
        internal static HashSet<string> CollectRetainedFolderNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (retainedFolderMembership.Count == 0)
                return names;
            var nameById = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kvp in folderIdsByName)
            {
                if (!string.IsNullOrEmpty(kvp.Value) && !nameById.ContainsKey(kvp.Value))
                    nameById[kvp.Value] = kvp.Key;
            }
            foreach (var kvp in retainedFolderMembership)
            {
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    if (nameById.TryGetValue(kvp.Value[i], out string name) && !string.IsNullOrEmpty(name))
                        names.Add(name);
                }
            }
            return names;
        }

        /// <summary>
        /// True when <paramref name="name"/> (case-insensitively) is a retained folder's name
        /// other than <paramref name="exceptName"/> (ordinal: the folder being renamed, which may
        /// itself hold retained members and keeps its id across the rename).
        /// </summary>
        internal static bool IsRetainedFolderName(string name, string exceptName = null)
        {
            if (string.IsNullOrEmpty(name) || retainedFolderMembership.Count == 0)
                return false;
            foreach (string retained in CollectRetainedFolderNames())
            {
                if (string.Equals(retained, name, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(retained, exceptName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        // Folder names the retained membership names: they stay live through the hierarchy prune.
        private static void AddRetainedFolderNamesTo(HashSet<string> liveGroupNames, HashSet<string> knownRecordingIds)
        {
            if (retainedFolderMembership.Count == 0)
                return;
            foreach (var kvp in retainedFolderMembership)
            {
                if (knownRecordingIds != null && knownRecordingIds.Contains(kvp.Key))
                    continue;
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    string name = FolderNameForId(kvp.Value[i]);
                    if (!string.IsNullOrEmpty(name))
                        liveGroupNames.Add(name);
                }
            }
        }

        /// <summary>
        /// After a cold load's trees are in memory: the retained membership keeps only the
        /// recordings that did not load (a tree held inert, a newer build's recording), so a
        /// recording deleted later in the session never comes back into a folder at the next save.
        /// </summary>
        internal static int DropRetainedMembershipOfLoadedRecordings(IEnumerable<string> loadedRecordingIds, string reason)
        {
            if (loadedRecordingIds == null || retainedFolderMembership.Count == 0)
                return 0;
            int dropped = 0;
            foreach (string id in loadedRecordingIds)
            {
                if (!string.IsNullOrEmpty(id) && retainedFolderMembership.Remove(id))
                    dropped++;
            }
            ParsekLog.Verbose("GroupHierarchy",
                $"Folder membership handed to the loaded recordings reason={reason ?? "<none>"} " +
                $"loaded={dropped.ToString(CultureInfo.InvariantCulture)} " +
                $"retained={retainedFolderMembership.Count.ToString(CultureInfo.InvariantCulture)}");
            return dropped;
        }

        /// <summary>
        /// Folds the folders a player made by hand back into the missions' own folders (owner
        /// ruling 2026-12-09, <see cref="ManualFolderFoldBack"/>): run once a cold load has every
        /// tree in memory. <paramref name="trees"/> are every tree in memory,
        /// <paramref name="otherRecordings"/> the known recordings in none of them. The folders
        /// a recording this build did not load names, and an inert tree's folders, pass through.
        /// One Info line when anything changed.
        /// </summary>
        internal static ManualFolderFoldBack.Result ApplyManualFolderFoldBack(
            IEnumerable<RecordingTree> trees,
            IEnumerable<Recording> otherRecordings,
            string reason)
        {
            var protectedNames = new List<string>(CollectRetainedFolderNames());
            InertRecordingTrees.AddGroupNamesTo(protectedNames);
            ManualFolderFoldBack.Result result = ManualFolderFoldBack.Apply(
                trees, otherRecordings, groupParents, hiddenGroups, protectedNames);
            if (result.Changed || result.DroppedFolders.Count > 0)
            {
                var ic = CultureInfo.InvariantCulture;
                var names = new List<string>(result.DroppedFolders);
                string shown = names.Count <= 20
                    ? string.Join(", ", names.ToArray())
                    : string.Join(", ", names.GetRange(0, 20).ToArray()) + ", ...";
                ParsekLog.Info("GroupHierarchy",
                    $"Manual folders folded back into mission folders reason={reason ?? "<none>"}: " +
                    $"droppedFolders={result.DroppedFolders.Count.ToString(ic)} " +
                    $"droppedMemberships={result.DroppedMemberships.ToString(ic)} " +
                    $"addedMemberships={result.AddedMemberships.ToString(ic)} " +
                    $"droppedNestings={result.DroppedNestings.ToString(ic)} " +
                    $"addedNestings={result.AddedNestings.ToString(ic)} " +
                    $"droppedHidden={result.DroppedHidden.ToString(ic)} " +
                    $"recordingsLeftAsIs={result.RecordingsLeftAsIs.ToString(ic)} " +
                    $"protected={protectedNames.Count.ToString(ic)} folders=[{shown}]");
            }
            else
            {
                ParsekLog.Verbose("GroupHierarchy",
                    $"Manual folder fold-back: nothing to fold reason={reason ?? "<none>"}");
            }
            return result;
        }

        // ---------------------------------------------------------------- FOLDERS codec

        /// <summary>
        /// Parses a <c>FOLDERS</c> node. Entries without an id or a name are skipped, a repeated id
        /// keeps its first entry, and a recording id repeated in one folder counts once. Pure.
        /// </summary>
        internal static List<FolderRecord> ParseFoldersNode(ConfigNode foldersNode, out int skipped)
        {
            skipped = 0;
            var result = new List<FolderRecord>();
            if (foldersNode == null)
                return result;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            ConfigNode[] entries = foldersNode.GetNodes(FolderNodeName);
            for (int i = 0; i < entries.Length; i++)
            {
                string id = entries[i].GetValue(FolderIdKey);
                string name = entries[i].GetValue(FolderNameKey);
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || !seenIds.Add(id))
                {
                    skipped++;
                    continue;
                }
                var rec = new FolderRecord
                {
                    Id = id,
                    Name = name,
                    ParentId = entries[i].GetValue(FolderParentKey),
                };
                string hidden = entries[i].GetValue(FolderHiddenKey);
                rec.Hidden = hidden != null && bool.TryParse(hidden, out bool h) && h;
                string[] members = entries[i].GetValues(FolderRecordingKey);
                for (int m = 0; m < members.Length; m++)
                {
                    if (!string.IsNullOrEmpty(members[m]) && !rec.RecordingIds.Contains(members[m]))
                        rec.RecordingIds.Add(members[m]);
                }
                result.Add(rec);
            }
            return result;
        }

        /// <summary>The <c>hideActive</c> flag a <c>FOLDERS</c> node carries (true when absent).</summary>
        internal static bool ReadFoldersHideActive(ConfigNode foldersNode)
        {
            string raw = foldersNode?.GetValue(FoldersHideActiveKey);
            return raw == null || !bool.TryParse(raw, out bool parsed) || parsed;
        }

        /// <summary>
        /// Writes one <c>FOLDER</c> per folder into a <c>FOLDERS</c> node. Pure over its inputs:
        /// <paramref name="folders"/> is written in the given order, recording ids sorted.
        /// </summary>
        internal static ConfigNode BuildFoldersNode(IList<FolderRecord> folders, bool hideActiveValue)
        {
            var node = new ConfigNode(FoldersNodeName);
            if (!hideActiveValue)
                node.AddValue(FoldersHideActiveKey, "False");
            if (folders == null)
                return node;
            for (int i = 0; i < folders.Count; i++)
            {
                FolderRecord f = folders[i];
                ConfigNode entry = node.AddNode(FolderNodeName);
                entry.AddValue(FolderIdKey, f.Id);
                entry.AddValue(FolderNameKey, f.Name);
                if (!string.IsNullOrEmpty(f.ParentId))
                    entry.AddValue(FolderParentKey, f.ParentId);
                if (f.Hidden)
                    entry.AddValue(FolderHiddenKey, "True");
                var ids = new List<string>(f.RecordingIds);
                ids.Sort(StringComparer.Ordinal);
                for (int r = 0; r < ids.Count; r++)
                    entry.AddValue(FolderRecordingKey, ids[r]);
            }
            return node;
        }

        // Cold load of a FOLDERS-shaped save: registry, nesting and the membership of every
        // recording id the table names (narrowed to the unloaded ones once the trees load).
        private static void LoadHierarchyFromFolders(ConfigNode foldersNode)
        {
            List<FolderRecord> folders = ParseFoldersNode(foldersNode, out int skipped);
            var nameById = new Dictionary<string, string>(StringComparer.Ordinal);
            int duplicateNames = 0;
            for (int i = 0; i < folders.Count; i++)
            {
                FolderRecord f = folders[i];
                if (folderIdsByName.ContainsKey(f.Name))
                    duplicateNames++;
                else
                    folderIdsByName[f.Name] = f.Id;
                nameById[f.Id] = f.Name;
            }

            int danglingParents = 0;
            int memberships = 0;
            for (int i = 0; i < folders.Count; i++)
            {
                FolderRecord f = folders[i];
                if (!string.IsNullOrEmpty(f.ParentId))
                {
                    if (nameById.TryGetValue(f.ParentId, out string parentName)
                        && !string.Equals(parentName, f.Name, StringComparison.Ordinal))
                        groupParents[f.Name] = parentName;
                    else
                        danglingParents++;
                }
                for (int r = 0; r < f.RecordingIds.Count; r++)
                {
                    string recId = f.RecordingIds[r];
                    if (!retainedFolderMembership.TryGetValue(recId, out List<string> list))
                    {
                        list = new List<string>();
                        retainedFolderMembership[recId] = list;
                    }
                    if (!list.Contains(f.Id))
                    {
                        list.Add(f.Id);
                        memberships++;
                    }
                }
            }

            var ic = CultureInfo.InvariantCulture;
            if (skipped > 0 || duplicateNames > 0 || danglingParents > 0)
                ParsekLog.Warn("GroupHierarchy",
                    $"FOLDERS: skipped={skipped.ToString(ic)} entries without id/name or with a repeated id, " +
                    $"duplicateNames={duplicateNames.ToString(ic)}, danglingParents={danglingParents.ToString(ic)}");
            ParsekLog.Info("GroupHierarchy",
                $"Loaded {folders.Count.ToString(ic)} folder(s) from FOLDERS: " +
                $"{groupParents.Count.ToString(ic)} nested, {memberships.ToString(ic)} membership(s) " +
                $"over {retainedFolderMembership.Count.ToString(ic)} recording id(s)");
        }

        private static void LoadHiddenFromFolders(ConfigNode foldersNode)
        {
            List<FolderRecord> folders = ParseFoldersNode(foldersNode, out _);
            for (int i = 0; i < folders.Count; i++)
            {
                if (folders[i].Hidden)
                    hiddenGroups.Add(folders[i].Name);
            }
            hideActive = ReadFoldersHideActive(foldersNode);
            ParsekLog.Info("GroupHierarchy",
                $"Loaded {hiddenGroups.Count.ToString(CultureInfo.InvariantCulture)} hidden folder(s) from FOLDERS, " +
                $"hideActive={hideActive}");
        }

        /// <summary>
        /// Builds the <c>FOLDERS</c> node from memory. Membership comes from every known recording's
        /// <see cref="Recording.RecordingGroups"/> (the committed and pending recordings plus
        /// <paramref name="extraRecordings"/>, the in-flight tree's), and from the retained
        /// membership for a recording this build did not load. Every folder a membership, the
        /// nesting, the hidden set or <paramref name="extraFolderNames"/> (the trees' auto folders)
        /// names is written with its id; a folder nothing names is dropped from the registry. No prune
        /// (the write half of <see cref="SaveInto"/>, and the surface the save round-trip test reads).
        /// </summary>
        internal static void WriteInto(
            ConfigNode node,
            IEnumerable<Recording> extraRecordings = null,
            IEnumerable<string> extraFolderNames = null)
        {
            node.RemoveNodes(FoldersNodeName);

            var namesByRecording = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int knownRecordings = 0;
            void AddRecording(Recording rec)
            {
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    return;
                if (!namesByRecording.TryGetValue(rec.RecordingId, out List<string> names))
                {
                    names = new List<string>();
                    namesByRecording[rec.RecordingId] = names;
                    knownRecordings++;
                }
                if (rec.RecordingGroups == null)
                    return;
                for (int g = 0; g < rec.RecordingGroups.Count; g++)
                {
                    string name = rec.RecordingGroups[g];
                    if (!string.IsNullOrEmpty(name) && !names.Contains(name))
                        names.Add(name);
                }
            }

            // [ERS-exempt] reason: folder membership is persisted for every recording the save
            // holds, superseded and NotCommitted rows included.
            List<Recording> known = RecordingFileJanitor.BuildKnownRecordingsForCleanup();
            for (int i = 0; i < known.Count; i++)
                AddRecording(known[i]);
            if (extraRecordings != null)
            {
                foreach (Recording rec in extraRecordings)
                    AddRecording(rec);
            }

            int retainedWritten = 0;
            foreach (var kvp in retainedFolderMembership)
            {
                if (namesByRecording.ContainsKey(kvp.Key))
                    continue;
                var names = new List<string>();
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    string name = FolderNameForId(kvp.Value[i]);
                    if (!string.IsNullOrEmpty(name) && !names.Contains(name))
                        names.Add(name);
                }
                if (names.Count == 0)
                    continue;
                namesByRecording[kvp.Key] = names;
                retainedWritten++;
            }

            var folderNames = new SortedSet<string>(StringComparer.Ordinal);
            var membersByName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int memberships = 0;
            foreach (var kvp in namesByRecording)
            {
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    string name = kvp.Value[i];
                    folderNames.Add(name);
                    if (!membersByName.TryGetValue(name, out List<string> members))
                    {
                        members = new List<string>();
                        membersByName[name] = members;
                    }
                    members.Add(kvp.Key);
                    memberships++;
                }
            }
            foreach (var kvp in groupParents)
            {
                if (!string.IsNullOrEmpty(kvp.Key)) folderNames.Add(kvp.Key);
                if (!string.IsNullOrEmpty(kvp.Value)) folderNames.Add(kvp.Value);
            }
            foreach (string name in hiddenGroups)
            {
                if (!string.IsNullOrEmpty(name)) folderNames.Add(name);
            }
            if (extraFolderNames != null)
            {
                foreach (string name in extraFolderNames)
                {
                    if (!string.IsNullOrEmpty(name)) folderNames.Add(name);
                }
            }

            // A folder nothing names any more is not written, and leaves the registry with it.
            var staleNames = new List<string>();
            foreach (string name in folderIdsByName.Keys)
            {
                if (!folderNames.Contains(name))
                    staleNames.Add(name);
            }
            for (int i = 0; i < staleNames.Count; i++)
                folderIdsByName.Remove(staleNames[i]);

            var records = new List<FolderRecord>(folderNames.Count);
            foreach (string name in folderNames)
            {
                var f = new FolderRecord { Id = EnsureFolderId(name), Name = name, Hidden = hiddenGroups.Contains(name) };
                if (groupParents.TryGetValue(name, out string parentName) && !string.IsNullOrEmpty(parentName))
                    f.ParentId = EnsureFolderId(parentName);
                if (membersByName.TryGetValue(name, out List<string> members))
                    f.RecordingIds.AddRange(members);
                records.Add(f);
            }

            if (records.Count == 0 && hideActive)
            {
                ParsekLog.Verbose("GroupHierarchy", "Saved no FOLDERS node (no folders, hideActive=True)");
                return;
            }

            node.AddNode(BuildFoldersNode(records, hideActive));
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("GroupHierarchy",
                $"Saved {records.Count.ToString(ic)} folder(s): memberships={memberships.ToString(ic)} " +
                $"knownRecordings={knownRecordings.ToString(ic)} retainedRecordings={retainedWritten.ToString(ic)} " +
                $"nested={groupParents.Count.ToString(ic)} hidden={hiddenGroups.Count.ToString(ic)} " +
                $"droppedIds={staleNames.Count.ToString(ic)} hideActive={hideActive}");
        }

        #endregion
    }
}
