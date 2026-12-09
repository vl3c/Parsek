using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Folds the folders a player made by hand back into the missions' own folders (owner ruling
    /// 2026-12-09: the Recordings tab has no manual folders any more; its folders are the
    /// missions' auto folders, docs/parsek-missions-design.md section 8). Run on a cold load,
    /// after every tree and its save membership is in memory.
    /// <para>An auto folder is any tree's root, <c>/ Debris</c> or <c>/ Crew</c> folder, or any
    /// recording's standalone auto folder. A protected folder holds a recording this build did
    /// not load (an inert tree's member, a newer build's recording) or belongs to a tree with no
    /// mission folder; it passes through verbatim. Every other folder is a manual one.</para>
    /// <para>Per recording: memberships in manual folders are dropped. A recording of a tree
    /// that has a mission folder keeps, of its OWN tree's three auto folders, only its target
    /// (debris in <c>/ Debris</c>, an EVA kerbal in <c>/ Crew</c>, everything else in the
    /// root); a membership in another tree's auto folder stays, because orphan adoption
    /// (<see cref="RecordingGroupStore.AdoptOrphanedRecordingsIntoTreeGroup"/>) puts recordings
    /// there legitimately. A recording left in no auto folder goes back into its target (a tree
    /// recording) or its own standalone folder. A recording of a tree with no mission folder is
    /// left as it is. Nesting keeps only <c>/ Debris</c> and <c>/ Crew</c> under their own root
    /// (added when missing) and protected entries; every other folder sits at the top. A hidden
    /// flag stays only on a folder that is still named.</para>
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
            /// <summary>Memberships that named an auto folder in another letter case.</summary>
            internal int RespelledMemberships;
            internal int DroppedNestings;
            internal int AddedNestings;
            internal int DroppedHidden;
            internal int RecordingsLeftAsIs;
            /// <summary>Recordings whose folders changed, now held from the optimizer's merge.</summary>
            internal int HeldFromMerge;

            internal bool Changed =>
                DroppedMemberships > 0 || AddedMemberships > 0 || RespelledMemberships > 0
                || DroppedNestings > 0
                || AddedNestings > 0 || DroppedHidden > 0;
        }

        private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

        // The working state of one fold-back, shared by its passes.
        private sealed class Work
        {
            internal readonly Result Result = new Result();
            internal readonly HashSet<string> ProtectedSet = new HashSet<string>(NameComparer);
            // Every folder name named before, so the dropped set can be reported.
            internal readonly HashSet<string> NamedBefore = new HashSet<string>(NameComparer);
            internal readonly List<RecordingTree> Trees = new List<RecordingTree>();
            internal readonly List<Recording> AllRecordings = new List<Recording>();
            internal readonly List<Recording> OtherRecordings = new List<Recording>();
            // Auto folder name (any case) -> its own spelling.
            internal readonly Dictionary<string, string> AutoNames =
                new Dictionary<string, string>(NameComparer);
            // Auto child folder -> its root, for the nesting pass.
            internal readonly Dictionary<string, string> AutoParentOf =
                new Dictionary<string, string>(NameComparer);
            internal readonly HashSet<string> RootNames = new HashSet<string>(NameComparer);
        }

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
            var work = new Work();
            if (protectedNames != null)
            {
                foreach (string name in protectedNames)
                    if (!string.IsNullOrEmpty(name)) work.ProtectedSet.Add(name);
            }

            CollectInputs(work, trees, otherRecordings);
            AddNestingNames(work.NamedBefore, groupParents);
            if (hiddenGroups != null)
                AddNames(work.NamedBefore, hiddenGroups);

            CollectAutoFolders(work);
            FoldMemberships(work);
            FoldNesting(groupParents, work.AutoParentOf, work.RootNames, work.ProtectedSet, work.Result);

            HashSet<string> keptNames = CollectKeptNames(work, groupParents);
            DropStaleHiddenFlags(hiddenGroups, keptNames, work.Result);
            foreach (string name in work.NamedBefore)
            {
                if (!keptNames.Contains(name))
                    work.Result.DroppedFolders.Add(name);
            }
            return work.Result;
        }

        // The trees (each once) and every recording, with every folder name they name.
        private static void CollectInputs(
            Work work, IEnumerable<RecordingTree> trees, IEnumerable<Recording> otherRecordings)
        {
            var seenTrees = new HashSet<RecordingTree>();
            if (trees != null)
            {
                foreach (RecordingTree tree in trees)
                {
                    if (tree == null || !seenTrees.Add(tree)) continue;
                    work.Trees.Add(tree);
                    if (tree.Recordings == null) continue;
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        if (rec == null) continue;
                        work.AllRecordings.Add(rec);
                        AddNames(work.NamedBefore, rec.RecordingGroups);
                    }
                }
            }
            if (otherRecordings == null)
                return;
            foreach (Recording rec in otherRecordings)
            {
                if (rec == null) continue;
                work.OtherRecordings.Add(rec);
                work.AllRecordings.Add(rec);
                AddNames(work.NamedBefore, rec.RecordingGroups);
            }
        }

        private static void AddNestingNames(
            ICollection<string> target, IDictionary<string, string> groupParents)
        {
            if (groupParents == null)
                return;
            foreach (var kvp in groupParents)
            {
                if (!string.IsNullOrEmpty(kvp.Key) && !target.Contains(kvp.Key)) target.Add(kvp.Key);
                if (!string.IsNullOrEmpty(kvp.Value) && !target.Contains(kvp.Value)) target.Add(kvp.Value);
            }
        }

        // Pass 1: the trees' own auto folder names (filled in where a tree has debris or crew
        // recordings and no name yet), the folders of rootless trees (protected), and every
        // recording's standalone auto folder.
        private static void CollectAutoFolders(Work work)
        {
            for (int t = 0; t < work.Trees.Count; t++)
            {
                RecordingTree tree = work.Trees[t];
                string root = tree.AutoGeneratedRootGroupName;
                if (string.IsNullOrEmpty(root))
                {
                    ProtectRootlessTree(work, tree);
                    continue;
                }
                FillMissingAutoChildNames(tree, root);
                work.AutoNames[root] = root;
                work.RootNames.Add(root);
                AddAutoChild(tree.AutoGeneratedDebrisGroupName, root, work.AutoNames, work.AutoParentOf);
                AddAutoChild(tree.AutoGeneratedCrewGroupName, root, work.AutoNames, work.AutoParentOf);
            }
            for (int i = 0; i < work.AllRecordings.Count; i++)
            {
                string own = work.AllRecordings[i].AutoAssignedStandaloneGroupName;
                if (!string.IsNullOrEmpty(own) && !work.AutoNames.ContainsKey(own))
                    work.AutoNames[own] = own;
            }
        }

        // No mission folder: nothing to fold into, so its folders pass through.
        private static void ProtectRootlessTree(Work work, RecordingTree tree)
        {
            if (tree.Recordings == null) return;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null) continue;
                work.Result.RecordingsLeftAsIs++;
                AddNames(work.ProtectedSet, rec.RecordingGroups);
            }
        }

        private static void FillMissingAutoChildNames(RecordingTree tree, string root)
        {
            if (tree.Recordings == null) return;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null) continue;
                if (rec.IsDebris && string.IsNullOrEmpty(tree.AutoGeneratedDebrisGroupName))
                    tree.AutoGeneratedDebrisGroupName = root + RecordingGroupStore.DebrisSubgroupSuffix;
                else if (!rec.IsDebris && !string.IsNullOrEmpty(rec.EvaCrewName)
                    && string.IsNullOrEmpty(tree.AutoGeneratedCrewGroupName))
                    tree.AutoGeneratedCrewGroupName = root + RecordingGroupStore.CrewSubgroupSuffix;
            }
        }

        // Pass 2: every recording's memberships.
        private static void FoldMemberships(Work work)
        {
            for (int t = 0; t < work.Trees.Count; t++)
            {
                RecordingTree tree = work.Trees[t];
                string root = tree.AutoGeneratedRootGroupName;
                if (string.IsNullOrEmpty(root) || tree.Recordings == null) continue;
                var ownAuto = new HashSet<string>(NameComparer) { root };
                if (!string.IsNullOrEmpty(tree.AutoGeneratedDebrisGroupName))
                    ownAuto.Add(tree.AutoGeneratedDebrisGroupName);
                if (!string.IsNullOrEmpty(tree.AutoGeneratedCrewGroupName))
                    ownAuto.Add(tree.AutoGeneratedCrewGroupName);

                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec == null) continue;
                    FoldRecording(rec, TargetFolder(tree, rec), ownAuto, work.AutoNames,
                        work.ProtectedSet, work.Result);
                }
            }
            for (int i = 0; i < work.OtherRecordings.Count; i++)
            {
                Recording rec = work.OtherRecordings[i];
                FoldRecording(rec, rec.AutoAssignedStandaloneGroupName, null, work.AutoNames,
                    work.ProtectedSet, work.Result);
            }
        }

        // Debris in / Debris, an EVA kerbal in / Crew, everything else in the root.
        private static string TargetFolder(RecordingTree tree, Recording rec)
        {
            if (rec.IsDebris)
                return tree.AutoGeneratedDebrisGroupName;
            if (!string.IsNullOrEmpty(rec.EvaCrewName))
                return tree.AutoGeneratedCrewGroupName;
            return tree.AutoGeneratedRootGroupName;
        }

        // The folders still named after the fold.
        private static HashSet<string> CollectKeptNames(
            Work work, IDictionary<string, string> groupParents)
        {
            var keptNames = new HashSet<string>(work.AutoNames.Values, NameComparer);
            for (int i = 0; i < work.AllRecordings.Count; i++)
                AddNames(keptNames, work.AllRecordings[i].RecordingGroups);
            AddNames(keptNames, work.ProtectedSet);
            AddNestingNames(keptNames, groupParents);
            return keptNames;
        }

        // A hidden flag stays only on a folder that is still named.
        private static void DropStaleHiddenFlags(
            ICollection<string> hiddenGroups, HashSet<string> keptNames, Result result)
        {
            if (hiddenGroups == null || hiddenGroups.Count == 0)
                return;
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

        private static void AddAutoChild(
            string child, string root, Dictionary<string, string> autoNames,
            Dictionary<string, string> autoParentOf)
        {
            if (string.IsNullOrEmpty(child)) return;
            autoNames[child] = child;
            if (!NameComparer.Equals(child, root))
                autoParentOf[child] = root;
        }

        // One recording, its memberships in their order: a manual folder is dropped; of its own
        // tree's auto folders only the target stays; another auto folder or a protected folder
        // stays (an auto folder in its own spelling). Left in no auto folder, it goes back into its target (when it has one).
        private static void FoldRecording(
            Recording rec, string target, HashSet<string> ownAuto, Dictionary<string, string> autoNames,
            HashSet<string> protectedSet, Result result)
        {
            List<string> before = rec.RecordingGroups;
            var after = new List<string>();
            bool inAuto = false;
            if (before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    string name = before[i];
                    bool keep;
                    if (string.IsNullOrEmpty(name) || ContainsName(after, name))
                        keep = false;
                    else if (ownAuto != null && ownAuto.Contains(name))
                        keep = target != null && NameComparer.Equals(name, target);
                    else
                        keep = autoNames.ContainsKey(name) || protectedSet.Contains(name);

                    if (!keep)
                    {
                        result.DroppedMemberships++;
                        continue;
                    }
                    string spelling;
                    if (autoNames.TryGetValue(name, out spelling))
                    {
                        inAuto = true;
                        if (!string.Equals(spelling, name, StringComparison.Ordinal))
                        {
                            result.RespelledMemberships++;
                            name = spelling;
                        }
                    }
                    after.Add(name);
                }
            }
            if (!inAuto && !string.IsNullOrEmpty(target))
            {
                after.Insert(0, target);
                result.AddedMemberships++;
            }

            if (before == null && after.Count == 0)
                return;
            if (before != null && SameList(before, after))
                return;
            rec.RecordingGroups = after;
            // Different folders kept this row from merging with a neighbour; the fold must
            // not let a merge happen the player's folders refused (RecordingOptimizer.CanAutoMerge).
            if (!rec.FolderMergeHold)
            {
                rec.FolderMergeHold = true;
                result.HeldFromMerge++;
            }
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

        private static bool SameList(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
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
