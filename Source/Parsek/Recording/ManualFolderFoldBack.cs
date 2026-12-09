using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Folds the folders a player made by hand back into the missions' own folders (owner ruling
    /// 2026-12-09: the Recordings tab has no manual folders any more; its folders are the
    /// missions' auto folders, docs/parsek-missions-design.md section 8). Run on a cold load,
    /// after every tree and its save membership is in memory.
    /// <para>The rule, per recording of a tree that has a mission folder: it sits in exactly its
    /// own auto folder (debris in the tree's <c>/ Debris</c> folder, an EVA kerbal in its
    /// <c>/ Crew</c> folder, everything else in the root folder), plus any protected folder it
    /// was already in. A recording outside such a tree keeps only its own standalone auto folder
    /// and protected folders. A recording of a tree with no mission folder is left as it is.
    /// Nesting keeps only <c>/ Debris</c> and <c>/ Crew</c> under their own root (added when
    /// missing) and protected entries; a mission root folder sits at the top. A hidden flag
    /// stays only on a kept folder.</para>
    /// <para>Protected folders pass through verbatim: a folder that holds a recording this build
    /// did not load (an inert tree's member, a newer build's recording), and the folders of the
    /// recordings left as they are.</para>
    /// <para>Pure over its inputs: it mutates only the recordings' folder lists, the trees'
    /// auto folder names, and the nesting and hidden collections it is handed. Folder names
    /// compare case-insensitively, as everywhere else.</para>
    /// </summary>
    internal static class ManualFolderFoldBack
    {
        /// <summary>The counts of one fold-back, for its one log line.</summary>
        internal sealed class Result
        {
            /// <summary>Folder names that were named before and are named by nothing kept.</summary>
            internal readonly SortedSet<string> DroppedFolders =
                new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            internal int DroppedMemberships;
            internal int AddedMemberships;
            internal int DroppedNestings;
            internal int AddedNestings;
            internal int DroppedHidden;
            internal int RecordingsLeftAsIs;

            internal bool Changed =>
                DroppedMemberships > 0 || AddedMemberships > 0 || DroppedNestings > 0
                || AddedNestings > 0 || DroppedHidden > 0;
        }

        private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

        /// <param name="trees">Every tree in memory (committed, pending, parked); null entries skipped.</param>
        /// <param name="otherRecordings">Recordings in none of <paramref name="trees"/>.</param>
        /// <param name="groupParents">Folder nesting, child name -> parent name (mutated).</param>
        /// <param name="hiddenGroups">Hidden folder names (mutated).</param>
        /// <param name="protectedNames">Folders kept verbatim (see the class comment).</param>
        internal static Result Apply(
            IEnumerable<RecordingTree> trees,
            IEnumerable<Recording> otherRecordings,
            IDictionary<string, string> groupParents,
            ICollection<string> hiddenGroups,
            IEnumerable<string> protectedNames)
        {
            var result = new Result();
            var protectedSet = new HashSet<string>(NameComparer);
            if (protectedNames != null)
            {
                foreach (string name in protectedNames)
                    if (!string.IsNullOrEmpty(name)) protectedSet.Add(name);
            }

            // Every folder name named before, so the dropped set can be reported.
            var namedBefore = new HashSet<string>(NameComparer);
            var treeList = new List<RecordingTree>();
            var seenTrees = new HashSet<RecordingTree>();
            if (trees != null)
            {
                foreach (RecordingTree tree in trees)
                {
                    if (tree == null || !seenTrees.Add(tree)) continue;
                    treeList.Add(tree);
                    if (tree.Recordings == null) continue;
                    foreach (Recording rec in tree.Recordings.Values)
                        AddNames(namedBefore, rec?.RecordingGroups);
                }
            }
            var otherList = new List<Recording>();
            if (otherRecordings != null)
            {
                foreach (Recording rec in otherRecordings)
                {
                    if (rec == null) continue;
                    otherList.Add(rec);
                    AddNames(namedBefore, rec.RecordingGroups);
                }
            }
            if (groupParents != null)
            {
                foreach (var kvp in groupParents)
                {
                    if (!string.IsNullOrEmpty(kvp.Key)) namedBefore.Add(kvp.Key);
                    if (!string.IsNullOrEmpty(kvp.Value)) namedBefore.Add(kvp.Value);
                }
            }
            if (hiddenGroups != null)
                AddNames(namedBefore, hiddenGroups);

            // The folders this fold keeps: protected ones, the mission folders, the standalone
            // auto folders, and the folders of the recordings left as they are.
            var keptNames = new HashSet<string>(protectedSet, NameComparer);
            // Auto child folder -> its root, for the nesting pass.
            var autoParentOf = new Dictionary<string, string>(NameComparer);
            var rootNames = new HashSet<string>(NameComparer);

            for (int t = 0; t < treeList.Count; t++)
            {
                RecordingTree tree = treeList[t];
                string root = tree.AutoGeneratedRootGroupName;
                if (string.IsNullOrEmpty(root))
                {
                    // No mission folder: nothing to fold into, so leave its recordings alone.
                    if (tree.Recordings == null) continue;
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        if (rec == null) continue;
                        result.RecordingsLeftAsIs++;
                        AddNames(keptNames, rec.RecordingGroups);
                        AddNames(protectedSet, rec.RecordingGroups);
                    }
                    continue;
                }

                keptNames.Add(root);
                rootNames.Add(root);
                if (tree.Recordings == null) continue;

                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec == null) continue;
                    string target = root;
                    if (rec.IsDebris)
                    {
                        if (string.IsNullOrEmpty(tree.AutoGeneratedDebrisGroupName))
                            tree.AutoGeneratedDebrisGroupName = root + RecordingGroupStore.DebrisSubgroupSuffix;
                        target = tree.AutoGeneratedDebrisGroupName;
                    }
                    else if (!string.IsNullOrEmpty(rec.EvaCrewName))
                    {
                        if (string.IsNullOrEmpty(tree.AutoGeneratedCrewGroupName))
                            tree.AutoGeneratedCrewGroupName = root + RecordingGroupStore.CrewSubgroupSuffix;
                        target = tree.AutoGeneratedCrewGroupName;
                    }
                    FoldRecording(rec, target, protectedSet, result);
                }

                if (!string.IsNullOrEmpty(tree.AutoGeneratedDebrisGroupName))
                {
                    keptNames.Add(tree.AutoGeneratedDebrisGroupName);
                    if (!NameComparer.Equals(tree.AutoGeneratedDebrisGroupName, root))
                        autoParentOf[tree.AutoGeneratedDebrisGroupName] = root;
                }
                if (!string.IsNullOrEmpty(tree.AutoGeneratedCrewGroupName))
                {
                    keptNames.Add(tree.AutoGeneratedCrewGroupName);
                    if (!NameComparer.Equals(tree.AutoGeneratedCrewGroupName, root))
                        autoParentOf[tree.AutoGeneratedCrewGroupName] = root;
                }
            }

            for (int i = 0; i < otherList.Count; i++)
            {
                Recording rec = otherList[i];
                string own = rec.AutoAssignedStandaloneGroupName;
                if (!string.IsNullOrEmpty(own))
                    keptNames.Add(own);
                FoldRecording(rec, null, protectedSet, result, own);
            }

            FoldNesting(groupParents, autoParentOf, rootNames, protectedSet, result);

            if (hiddenGroups != null && hiddenGroups.Count > 0)
            {
                var drop = new List<string>();
                foreach (string name in hiddenGroups)
                {
                    if (string.IsNullOrEmpty(name) || !keptNames.Contains(name))
                        drop.Add(name);
                }
                for (int i = 0; i < drop.Count; i++)
                    hiddenGroups.Remove(drop[i]);
                result.DroppedHidden = drop.Count;
            }

            foreach (string name in namedBefore)
            {
                if (!keptNames.Contains(name))
                    result.DroppedFolders.Add(name);
            }
            return result;
        }

        // One recording: its own target folder (when it has one), then the protected folders it
        // was already in (and, for a standalone recording, its own standalone folder), in their
        // order; every other membership is dropped.
        private static void FoldRecording(
            Recording rec, string target, HashSet<string> protectedSet, Result result,
            string alsoKeep = null)
        {
            List<string> before = rec.RecordingGroups;
            var after = new List<string>();
            bool targetPresent = false;
            if (!string.IsNullOrEmpty(target))
                after.Add(target);
            if (before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    string name = before[i];
                    if (string.IsNullOrEmpty(name))
                    {
                        result.DroppedMemberships++;
                        continue;
                    }
                    if (target != null && NameComparer.Equals(name, target))
                    {
                        if (targetPresent) result.DroppedMemberships++;
                        targetPresent = true;
                        continue;
                    }
                    bool keep = protectedSet.Contains(name)
                        || (alsoKeep != null && NameComparer.Equals(name, alsoKeep));
                    if (keep && !ContainsName(after, name))
                        after.Add(name);
                    else
                        result.DroppedMemberships++;
                }
            }
            if (target != null && !targetPresent)
                result.AddedMemberships++;

            if (before == null && after.Count == 0)
                return;
            rec.RecordingGroups = after;
        }

        private static void FoldNesting(
            IDictionary<string, string> groupParents,
            Dictionary<string, string> autoParentOf,
            HashSet<string> rootNames,
            HashSet<string> protectedSet,
            Result result)
        {
            if (groupParents == null)
                return;

            var drop = new List<string>();
            foreach (var kvp in groupParents)
            {
                string child = kvp.Key;
                if (string.IsNullOrEmpty(child)) { drop.Add(child); continue; }
                string ownParent;
                if (autoParentOf.TryGetValue(child, out ownParent))
                {
                    // A Debris / Crew folder: only under its own root (fixed below).
                    if (!NameComparer.Equals(kvp.Value, ownParent))
                        drop.Add(child);
                    continue;
                }
                if (rootNames.Contains(child))
                {
                    drop.Add(child); // a mission folder sits at the top
                    continue;
                }
                if (protectedSet.Contains(child))
                    continue; // kept verbatim
                drop.Add(child);
            }
            for (int i = 0; i < drop.Count; i++)
                groupParents.Remove(drop[i]);
            result.DroppedNestings = drop.Count;

            foreach (var kvp in autoParentOf)
            {
                if (groupParents.ContainsKey(kvp.Key))
                    continue;
                groupParents[kvp.Key] = kvp.Value;
                result.AddedNestings++;
            }
        }

        private static void AddNames(ICollection<string> target, IEnumerable<string> names)
        {
            if (names == null) return;
            foreach (string name in names)
            {
                if (!string.IsNullOrEmpty(name) && !target.Contains(name))
                    target.Add(name);
            }
        }

        private static bool ContainsName(List<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
                if (NameComparer.Equals(names[i], name)) return true;
            return false;
        }
    }
}
