using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class GroupManagementTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GroupManagementTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GroupHierarchyStore.ResetGroupsForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GroupHierarchyStore.ResetGroupsForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        private static Recording MakeTreeRecording(string id, string name, string treeId,
            bool isDebris = false, string evaCrewName = null)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                TreeId = treeId,
                IsDebris = isDebris,
                EvaCrewName = evaCrewName,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 200.0 }
                }
            };
        }

        // ─── IsInAncestorChain ──────────────────────────────────────────────

        [Fact]
        public void IsInAncestorChain_DirectParent_ReturnsTrue()
        {
            GroupHierarchyStore.groupParents["Child"] = "Parent";

            Assert.True(GroupHierarchyStore.IsInAncestorChain("Child", "Parent"));
        }

        [Fact]
        public void IsInAncestorChain_Grandparent_ReturnsTrue()
        {
            GroupHierarchyStore.groupParents["C"] = "B";
            GroupHierarchyStore.groupParents["B"] = "A";

            Assert.True(GroupHierarchyStore.IsInAncestorChain("C", "A"));
        }

        [Fact]
        public void IsInAncestorChain_Self_ReturnsTrue()
        {
            Assert.True(GroupHierarchyStore.IsInAncestorChain("X", "X"));
        }

        [Fact]
        public void IsInAncestorChain_Unrelated_ReturnsFalse()
        {
            GroupHierarchyStore.groupParents["A"] = "Root";
            GroupHierarchyStore.groupParents["B"] = "Root";

            Assert.False(GroupHierarchyStore.IsInAncestorChain("A", "B"));
        }

        [Fact]
        public void IsInAncestorChain_EmptyGroupParents_ReturnsFalse()
        {
            // groupParents is empty after ResetGroupsForTesting
            Assert.False(GroupHierarchyStore.IsInAncestorChain("Alpha", "Beta"));
        }

        [Fact]
        public void IsInAncestorChain_MaxDepthGuard_DoesNotHang()
        {
            // Build a chain of 150 groups — exceeds the 100-depth guard
            for (int i = 0; i < 150; i++)
                GroupHierarchyStore.groupParents[$"G{i + 1}"] = $"G{i}";

            // Should hit max depth and return true (assumes cycle)
            bool result = GroupHierarchyStore.IsInAncestorChain("G150", "G0");
            Assert.True(result);
            Assert.Contains(logLines, l => l.Contains("max depth reached"));
        }

        [Fact]
        public void IsInAncestorChain_NullGroup_ReturnsFalse()
        {
            Assert.False(GroupHierarchyStore.IsInAncestorChain(null, "A"));
        }

        [Fact]
        public void IsInAncestorChain_NullCandidate_ReturnsFalse()
        {
            Assert.False(GroupHierarchyStore.IsInAncestorChain("A", null));
        }

        // ─── SetGroupParent ────────────────────────────────────────────────

        [Fact]
        public void SetGroupParent_NormalAssignment_ReturnsTrue()
        {
            bool result = GroupHierarchyStore.SetGroupParent("Child", "Parent");

            Assert.True(result);
            Assert.True(GroupHierarchyStore.groupParents.ContainsKey("Child"));
            Assert.Contains(logLines, l => l.Contains("assigned to parent group"));
        }

        [Fact]
        public void SetGroupParent_NullParent_RemovesFromHierarchy()
        {
            GroupHierarchyStore.groupParents["Child"] = "Parent";

            bool result = GroupHierarchyStore.SetGroupParent("Child", null);

            Assert.True(result);
            Assert.False(GroupHierarchyStore.groupParents.ContainsKey("Child"));
            Assert.Contains(logLines, l => l.Contains("moved to root level"));
        }

        [Fact]
        public void SetGroupParent_CycleDetection_ReturnsFalse()
        {
            GroupHierarchyStore.SetGroupParent("B", "A");

            bool result = GroupHierarchyStore.SetGroupParent("A", "B");

            Assert.False(result);
            Assert.Contains(logLines, l => l.Contains("would create cycle"));
        }

        [Fact]
        public void SetGroupParent_SelfAssignment_ReturnsFalse()
        {
            bool result = GroupHierarchyStore.SetGroupParent("X", "X");

            Assert.False(result);
        }

        [Fact]
        public void SetGroupParent_EmptyChild_ReturnsFalse()
        {
            bool result = GroupHierarchyStore.SetGroupParent("", "Parent");

            Assert.False(result);
        }

        // ─── PruneUnusedHierarchyEntries ───────────────────────────────────

        [Fact]
        public void PruneUnusedHierarchyEntries_KeepsLiveAncestorsAndRemovesStaleAutoGroups()
        {
            GroupHierarchyStore.groupParents["Kerbal X / Debris"] = "Kerbal X";
            GroupHierarchyStore.groupParents["Kerbal X #2 / Debris"] = "Kerbal X #2";
            GroupHierarchyStore.hiddenGroups.Add("Kerbal X #2 / Debris");

            var liveMain = new Recording
            {
                RecordingId = "rec-live-main",
                VesselName = "Kerbal X",
                RecordingGroups = new List<string> { "Kerbal X" }
            };
            var liveDebris = new Recording
            {
                RecordingId = "rec-live-debris",
                VesselName = "Kerbal X Debris",
                RecordingGroups = new List<string> { "Kerbal X / Debris" }
            };
            var oldSuperseded = new Recording
            {
                RecordingId = "rec-old-superseded",
                VesselName = "Old Booster",
                RecordingGroups = new List<string> { "Kerbal X #2 / Debris" }
            };
            var newSuperseding = new Recording
            {
                RecordingId = "rec-new-superseding",
                VesselName = "New Booster",
                RecordingGroups = new List<string> { "Kerbal X" }
            };
            RecordingStore.AddRecordingWithTreeForTesting(liveMain);
            RecordingStore.AddRecordingWithTreeForTesting(liveDebris);
            RecordingStore.AddRecordingWithTreeForTesting(oldSuperseded);
            RecordingStore.AddRecordingWithTreeForTesting(newSuperseding);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_groups",
                        OldRecordingId = oldSuperseded.RecordingId,
                        NewRecordingId = newSuperseding.RecordingId
                    }
                }
            });

            int removed = GroupHierarchyStore.PruneUnusedHierarchyEntriesFromCommittedRecordings("test");

            Assert.Equal(2, removed);
            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Debris", out var parent));
            Assert.Equal("Kerbal X", parent);
            Assert.False(GroupHierarchyStore.HasGroupParent("Kerbal X #2 / Debris"));
            Assert.DoesNotContain("Kerbal X #2 / Debris", GroupHierarchyStore.HiddenGroups);
            Assert.Contains(logLines, l =>
                l.Contains("[GroupHierarchy]")
                && l.Contains("Pruned stale group hierarchy")
                && l.Contains("reason=test"));
        }

        [Fact]
        public void PruneUnusedHierarchyEntries_PendingTreeGroupsKeepHierarchyWhenCommittedEmpty()
        {
            GroupHierarchyStore.groupParents["Kerbal X / Debris"] = "Kerbal X";
            GroupHierarchyStore.hiddenGroups.Add("Kerbal X / Debris");

            var root = MakeTreeRecording("pending-root", "Kerbal X", "tree-pending-groups");
            root.RecordingGroups = new List<string> { "Kerbal X" };
            var debris = MakeTreeRecording(
                "pending-debris",
                "Kerbal X Debris",
                "tree-pending-groups",
                isDebris: true);
            debris.RecordingGroups = new List<string> { "Kerbal X / Debris" };
            var tree = new RecordingTree
            {
                Id = "tree-pending-groups",
                TreeName = "Kerbal X",
            };
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(debris);
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Finalized);

            int removed = GroupHierarchyStore.PruneUnusedHierarchyEntriesFromCommittedRecordings("test-pending");

            Assert.Equal(0, removed);
            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Debris", out var parent));
            Assert.Equal("Kerbal X", parent);
            Assert.Contains("Kerbal X / Debris", GroupHierarchyStore.HiddenGroups);
        }

        [Fact]
        public void PruneUnusedHierarchyEntries_PendingTreeSupersededGroupsStillPruned()
        {
            GroupHierarchyStore.groupParents["Old Mission / Debris"] = "Old Mission";
            GroupHierarchyStore.hiddenGroups.Add("Old Mission / Debris");

            var oldRec = MakeTreeRecording("pending-old", "Old Booster", "tree-pending-superseded");
            oldRec.RecordingGroups = new List<string> { "Old Mission / Debris" };
            var newRec = MakeTreeRecording("pending-new", "New Booster", "tree-pending-superseded");
            newRec.RecordingGroups = new List<string> { "Kerbal X" };
            var tree = new RecordingTree
            {
                Id = "tree-pending-superseded",
                TreeName = "Kerbal X",
            };
            tree.AddOrReplaceRecording(oldRec);
            tree.AddOrReplaceRecording(newRec);
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Finalized);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_pending_groups",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId,
                    }
                }
            });

            int removed = GroupHierarchyStore.PruneUnusedHierarchyEntriesFromCommittedRecordings("test-pending-superseded");

            Assert.Equal(2, removed);
            Assert.False(GroupHierarchyStore.HasGroupParent("Old Mission / Debris"));
            Assert.DoesNotContain("Old Mission / Debris", GroupHierarchyStore.HiddenGroups);
        }

        [Fact]
        public void PruneUnusedHierarchyEntries_RewindRetiredGroupsStillPruned()
        {
            GroupHierarchyStore.groupParents["Retired Mission / Debris"] = "Retired Mission";
            GroupHierarchyStore.hiddenGroups.Add("Retired Mission / Debris");

            var retired = MakeTreeRecording("retired-fork", "Retired Booster", "tree-retired-groups");
            retired.RecordingGroups = new List<string> { "Retired Mission / Debris" };
            var restored = MakeTreeRecording("restored-origin", "Restored Booster", "tree-retired-groups");
            restored.RecordingGroups = new List<string> { "Restored Mission" };
            RecordingStore.AddRecordingWithTreeForTesting(retired);
            RecordingStore.AddRecordingWithTreeForTesting(restored);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>
                {
                    new RecordingRewindRetirement
                    {
                        RetirementId = "rrt_retired_fork",
                        RecordingId = retired.RecordingId,
                        RestoredRecordingId = restored.RecordingId,
                        Reason = RecordingRewindRetirement.DefaultReason
                    }
                }
            });

            int removed = GroupHierarchyStore.PruneUnusedHierarchyEntriesFromCommittedRecordings("test-retired");

            Assert.Equal(2, removed);
            Assert.False(GroupHierarchyStore.HasGroupParent("Retired Mission / Debris"));
            Assert.DoesNotContain("Retired Mission / Debris", GroupHierarchyStore.HiddenGroups);
        }

        // ─── RenameGroupInHierarchy ────────────────────────────────────────

        [Fact]
        public void RenameGroupInHierarchy_UpdatesAsChild()
        {
            GroupHierarchyStore.groupParents["OldName"] = "Parent";

            GroupHierarchyStore.RenameGroupInHierarchy("OldName", "NewName");

            Assert.False(GroupHierarchyStore.groupParents.ContainsKey("OldName"));
            Assert.True(GroupHierarchyStore.groupParents.ContainsKey("NewName"));
            Assert.Contains(logLines, l => l.Contains("RenameGroupInHierarchy"));
        }

        [Fact]
        public void RenameGroupInHierarchy_UpdatesAsParent()
        {
            GroupHierarchyStore.groupParents["Child"] = "OldParent";

            GroupHierarchyStore.RenameGroupInHierarchy("OldParent", "NewParent");

            Assert.True(GroupHierarchyStore.groupParents.ContainsKey("Child"));
            string parentVal;
            GroupHierarchyStore.groupParents.TryGetValue("Child", out parentVal);
            Assert.Equal("NewParent", parentVal);
        }

        [Fact]
        public void RenameGroupInHierarchy_BothKeyAndValue()
        {
            // "Mid" is both a child of "Top" and a parent of "Bottom"
            GroupHierarchyStore.groupParents["Mid"] = "Top";
            GroupHierarchyStore.groupParents["Bottom"] = "Mid";

            GroupHierarchyStore.RenameGroupInHierarchy("Mid", "Middle");

            Assert.False(GroupHierarchyStore.groupParents.ContainsKey("Mid"));
            Assert.True(GroupHierarchyStore.groupParents.ContainsKey("Middle"));
            string topParent;
            GroupHierarchyStore.groupParents.TryGetValue("Middle", out topParent);
            Assert.Equal("Top", topParent);
            string bottomParent;
            GroupHierarchyStore.groupParents.TryGetValue("Bottom", out bottomParent);
            Assert.Equal("Middle", bottomParent);
        }

        [Fact]
        public void RenameGroupInHierarchy_SameName_NoOp()
        {
            GroupHierarchyStore.groupParents["X"] = "Root";

            GroupHierarchyStore.RenameGroupInHierarchy("X", "X");

            // No log emitted since it's a no-op
            Assert.DoesNotContain(logLines, l => l.Contains("RenameGroupInHierarchy"));
        }

        // ─── RecordingGroupStore.RenameGroup ────────────────────────────────────

        [Fact]
        public void RenameGroup_RenamesInAllRecordingGroupLists()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Vessel1",
                RecordingGroups = new List<string> { "OldName" }
            });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Vessel2",
                RecordingGroups = new List<string> { "OldName" }
            });

            bool result = RecordingGroupStore.RenameGroup("OldName", "NewName", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees);

            Assert.True(result);
            Assert.Contains("NewName", RecordingStore.CommittedRecordings[0].RecordingGroups);
            Assert.Contains("NewName", RecordingStore.CommittedRecordings[1].RecordingGroups);
            Assert.DoesNotContain("OldName", RecordingStore.CommittedRecordings[0].RecordingGroups);
            Assert.Contains(logLines, l =>
                l.Contains("RenameGroup") && l.Contains("2 recordings updated"));
        }

        [Fact]
        public void RenameGroup_ReturnsFalseOnCollision()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Vessel1",
                RecordingGroups = new List<string> { "GroupA" }
            });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Vessel2",
                RecordingGroups = new List<string> { "GroupB" }
            });

            bool result = RecordingGroupStore.RenameGroup("GroupA", "GroupB", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees);

            Assert.False(result);
            // Original names should be unchanged
            Assert.Contains("GroupA", RecordingStore.CommittedRecordings[0].RecordingGroups);
            Assert.Contains("GroupB", RecordingStore.CommittedRecordings[1].RecordingGroups);
            Assert.Contains(logLines, l => l.Contains("name already exists"));
        }

        [Fact]
        public void RenameGroup_HandlesMultipleGroups()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Multi",
                RecordingGroups = new List<string> { "Alpha", "Beta", "Gamma" }
            });

            bool result = RecordingGroupStore.RenameGroup("Beta", "BetaRenamed", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees);

            Assert.True(result);
            var groups = RecordingStore.CommittedRecordings[0].RecordingGroups;
            Assert.Contains("Alpha", groups);
            Assert.Contains("BetaRenamed", groups);
            Assert.Contains("Gamma", groups);
            Assert.DoesNotContain("Beta", groups);
        }

        [Fact]
        public void RenameGroup_SameName_ReturnsFalse()
        {
            bool result = RecordingGroupStore.RenameGroup("Same", "Same", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees);

            Assert.False(result);
        }

        [Fact]
        public void RenameGroup_RenamedMissionFoldersStayTheTreesOwn()
        {
            var root = MakeTreeRecording("root", "Mission", "tree-mission");
            var crew = MakeTreeRecording("crew", "Jeb", "tree-mission", evaCrewName: "Jeb");
            crew.ParentRecordingId = root.RecordingId;

            var tree = new RecordingTree
            {
                Id = "tree-mission",
                TreeName = "Mission",
                RootRecordingId = root.RecordingId,
                Recordings = new Dictionary<string, Recording>
                {
                    [root.RecordingId] = root,
                    [crew.RecordingId] = crew
                }
            };

            TreeCommitService.CommitTree(tree);

            string rootGroup = root.RecordingGroups[0];
            string crewGroup = crew.RecordingGroups[0];

            Assert.True(RecordingGroupStore.RenameGroup(rootGroup, "Flight Alpha", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees));
            GroupHierarchyStore.RenameGroupInHierarchy(rootGroup, "Flight Alpha");

            Assert.True(RecordingGroupStore.RenameGroup(crewGroup, "Crew Notes", RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees));
            GroupHierarchyStore.RenameGroupInHierarchy(crewGroup, "Crew Notes");

            // The tree's own folder fields follow the rename.
            Assert.Equal("Flight Alpha", tree.AutoGeneratedRootGroupName);
            Assert.Equal("Crew Notes", tree.AutoGeneratedCrewGroupName);
        }

        [Fact]
        public void RepairAutoGeneratedTreeGroups_RestoresDebrisSubgroupAfterDiscardRestore()
        {
            var root = MakeTreeRecording("root", "Kerbal X", "tree-refly-discard");
            root.RecordingGroups = new List<string> { "Kerbal X" };

            var debrisDirectRoot = MakeTreeRecording(
                "debris-direct-root",
                "Kerbal X Debris A",
                "tree-refly-discard",
                isDebris: true);
            debrisDirectRoot.ParentRecordingId = root.RecordingId;
            debrisDirectRoot.RecordingGroups = new List<string> { "Kerbal X" };

            var debrisUngrouped = MakeTreeRecording(
                "debris-ungrouped",
                "Kerbal X Debris B",
                "tree-refly-discard",
                isDebris: true);
            debrisUngrouped.ParentRecordingId = root.RecordingId;
            debrisUngrouped.RecordingGroups = null;

            var tree = new RecordingTree
            {
                Id = "tree-refly-discard",
                TreeName = "Kerbal X",
                RootRecordingId = root.RecordingId,
                AutoGeneratedRootGroupName = "Kerbal X",
                AutoGeneratedDebrisGroupName = null,
                Recordings = new Dictionary<string, Recording>
                {
                    [root.RecordingId] = root,
                    [debrisDirectRoot.RecordingId] = debrisDirectRoot,
                    [debrisUngrouped.RecordingId] = debrisUngrouped
                }
            };

            int changed = RecordingGroupStore.RepairAutoGeneratedTreeGroups(tree);

            Assert.True(changed > 0);
            Assert.Equal("Kerbal X", tree.AutoGeneratedRootGroupName);
            Assert.Equal("Kerbal X / Debris", tree.AutoGeneratedDebrisGroupName);
            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Debris", out var parent));
            Assert.Equal("Kerbal X", parent);
            Assert.Contains("Kerbal X", root.RecordingGroups);
            Assert.Contains("Kerbal X / Debris", debrisDirectRoot.RecordingGroups);
            Assert.DoesNotContain("Kerbal X", debrisDirectRoot.RecordingGroups);
            Assert.Contains("Kerbal X / Debris", debrisUngrouped.RecordingGroups);
            Assert.Contains(logLines, l =>
                l.Contains("[RecordingStore]")
                && l.Contains("RepairAutoGeneratedTreeGroups")
                && l.Contains("debris='Kerbal X / Debris'"));
        }

        [Fact]
        public void RepairAutoGeneratedTreeGroups_RestoresCrewSubgroupAfterDiscardRestore()
        {
            var root = MakeTreeRecording("root", "Kerbal X", "tree-refly-discard-crew");
            root.RecordingGroups = new List<string> { "Kerbal X" };

            var crewDirectRoot = MakeTreeRecording(
                "crew-direct-root",
                "Jebediah Kerman",
                "tree-refly-discard-crew",
                evaCrewName: "Jebediah Kerman");
            crewDirectRoot.ParentRecordingId = root.RecordingId;
            crewDirectRoot.RecordingGroups = new List<string> { "Kerbal X" };

            var tree = new RecordingTree
            {
                Id = "tree-refly-discard-crew",
                TreeName = "Kerbal X",
                RootRecordingId = root.RecordingId,
                AutoGeneratedRootGroupName = "Kerbal X",
                AutoGeneratedCrewGroupName = null,
                Recordings = new Dictionary<string, Recording>
                {
                    [root.RecordingId] = root,
                    [crewDirectRoot.RecordingId] = crewDirectRoot
                }
            };

            int changed = RecordingGroupStore.RepairAutoGeneratedTreeGroups(tree);

            Assert.True(changed > 0);
            Assert.Equal("Kerbal X / Crew", tree.AutoGeneratedCrewGroupName);
            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Crew", out var parent));
            Assert.Equal("Kerbal X", parent);
            Assert.Contains("Kerbal X / Crew", crewDirectRoot.RecordingGroups);
            Assert.DoesNotContain("Kerbal X", crewDirectRoot.RecordingGroups);
        }

        [Fact]
        public void RepairAutoGeneratedTreeGroups_PreservesExistingChildGroupParent()
        {
            var root = MakeTreeRecording("root", "Kerbal X", "tree-refly-discard-parent");
            root.RecordingGroups = new List<string> { "Kerbal X" };

            var debris = MakeTreeRecording(
                "debris",
                "Kerbal X Debris",
                "tree-refly-discard-parent",
                isDebris: true);
            debris.ParentRecordingId = root.RecordingId;
            debris.RecordingGroups = new List<string> { "Kerbal X / Debris" };

            var tree = new RecordingTree
            {
                Id = "tree-refly-discard-parent",
                TreeName = "Kerbal X",
                RootRecordingId = root.RecordingId,
                AutoGeneratedRootGroupName = "Kerbal X",
                AutoGeneratedDebrisGroupName = "Kerbal X / Debris",
                Recordings = new Dictionary<string, Recording>
                {
                    [root.RecordingId] = root,
                    [debris.RecordingId] = debris
                }
            };
            GroupHierarchyStore.SetGroupParent("Kerbal X / Debris", "Custom Folder");

            RecordingGroupStore.RepairAutoGeneratedTreeGroups(tree);

            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Debris", out var parent));
            Assert.Equal("Custom Folder", parent);
        }

        // ─── AssignTreeMemberToExistingAutoGroup (live Re-Fly fork nesting) ──

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_RootMember_NestsUnderExistingFolder()
        {
            var fork = MakeTreeRecording("rec_fork", "Kerbal X", "tree-live-refly");
            var tree = new RecordingTree
            {
                Id = "tree-live-refly",
                TreeName = "Kerbal X",
                AutoGeneratedRootGroupName = "Kerbal X",
            };

            bool changed = RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork);

            Assert.True(changed);
            Assert.Contains("Kerbal X", fork.RecordingGroups);
            Assert.Contains(logLines, l =>
                l.Contains("[RecordingStore]")
                && l.Contains("Assigned tree member rec=rec_fork")
                && l.Contains("'Kerbal X'"));
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_DebrisMember_NestsUnderDebrisSubgroup()
        {
            var fork = MakeTreeRecording("rec_debris_fork", "Kerbal X Booster", "tree-live-refly-debris",
                isDebris: true);
            var tree = new RecordingTree
            {
                Id = "tree-live-refly-debris",
                TreeName = "Kerbal X",
                AutoGeneratedRootGroupName = "Kerbal X",
            };

            bool changed = RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork);

            Assert.True(changed);
            Assert.Contains("Kerbal X / Debris", fork.RecordingGroups);
            Assert.DoesNotContain("Kerbal X", fork.RecordingGroups);
            Assert.Equal("Kerbal X / Debris", tree.AutoGeneratedDebrisGroupName);
            Assert.True(GroupHierarchyStore.TryGetGroupParent("Kerbal X / Debris", out var parent));
            Assert.Equal("Kerbal X", parent);
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_CrewMember_NestsUnderCrewSubgroup()
        {
            var fork = MakeTreeRecording("rec_crew_fork", "Jeb", "tree-live-refly-crew",
                evaCrewName: "Jebediah Kerman");
            var tree = new RecordingTree
            {
                Id = "tree-live-refly-crew",
                TreeName = "Kerbal X",
                AutoGeneratedRootGroupName = "Kerbal X",
            };

            bool changed = RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork);

            Assert.True(changed);
            Assert.Contains("Kerbal X / Crew", fork.RecordingGroups);
            Assert.Equal("Kerbal X / Crew", tree.AutoGeneratedCrewGroupName);
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_NoAutoRootGroup_NoOp()
        {
            // A single-recording tree never got a mission folder. A fork added to
            // it should stay standalone (no group) to match its sibling's row,
            // not spawn a folder of one.
            var fork = MakeTreeRecording("rec_fork", "Lonely", "tree-no-folder");
            var tree = new RecordingTree
            {
                Id = "tree-no-folder",
                TreeName = "Lonely",
                AutoGeneratedRootGroupName = null,
            };

            bool changed = RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork);

            Assert.False(changed);
            Assert.True(fork.RecordingGroups == null || fork.RecordingGroups.Count == 0);
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_SecondCall_IsIdempotent()
        {
            var fork = MakeTreeRecording("rec_fork", "Kerbal X", "tree-live-refly-idem");
            var tree = new RecordingTree
            {
                Id = "tree-live-refly-idem",
                TreeName = "Kerbal X",
                AutoGeneratedRootGroupName = "Kerbal X",
            };

            Assert.True(RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork));
            Assert.False(RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork));
            Assert.Single(fork.RecordingGroups, g => g == "Kerbal X");
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_NullArgs_NoOp()
        {
            var tree = new RecordingTree { Id = "t", AutoGeneratedRootGroupName = "Kerbal X" };
            Assert.False(RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(null, null));
            Assert.False(RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, null));
        }

        [Fact]
        public void AssignTreeMemberToExistingAutoGroup_PreExistingManualGroup_AppendsAutoGroup()
        {
            // A fork the user already filed into a manual folder keeps that
            // membership and additionally joins the mission folder (multi-group).
            var fork = MakeTreeRecording("rec_fork", "Kerbal X", "tree-live-refly-manual");
            fork.RecordingGroups = new List<string> { "My Custom Folder" };
            var tree = new RecordingTree
            {
                Id = "tree-live-refly-manual",
                TreeName = "Kerbal X",
                AutoGeneratedRootGroupName = "Kerbal X",
            };

            bool changed = RecordingGroupStore.AssignTreeMemberToExistingAutoGroup(tree, fork);

            Assert.True(changed);
            Assert.Contains("My Custom Folder", fork.RecordingGroups);
            Assert.Contains("Kerbal X", fork.RecordingGroups);
        }

        // ─── RecordingGroupStore.GetGroupNames ──────────────────────────────────

        [Fact]
        public void GetGroupNames_ReturnsDistinctSortedNames()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "V1",
                RecordingGroups = new List<string> { "Zebra", "Alpha" }
            });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "V2",
                RecordingGroups = new List<string> { "Alpha", "Middle" }
            });

            var names = RecordingGroupStore.GetGroupNames(RecordingStore.CommittedRecordings);

            Assert.True(names.Count == 3);
            Assert.Equal("Alpha", names[0]);
            Assert.Equal("Middle", names[1]);
            Assert.Equal("Zebra", names[2]);
        }

        [Fact]
        public void GetGroupNames_EmptyRecordings_ReturnsEmptyList()
        {
            var names = RecordingGroupStore.GetGroupNames(RecordingStore.CommittedRecordings);

            Assert.True(names.Count == 0);
        }

        [Fact]
        public void GetGroupNames_AllNullGroups_ReturnsEmptyList()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "V1",
                RecordingGroups = null
            });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "V2",
                RecordingGroups = null
            });

            var names = RecordingGroupStore.GetGroupNames(RecordingStore.CommittedRecordings);

            Assert.True(names.Count == 0);
        }

        // ─── hiddenGroups persistence ───────────────────────────────────────

        [Fact]
        public void HiddenGroups_LoadHiddenGroups_ReadsBack()
        {
            // Bug: LoadHiddenGroups fails to populate hiddenGroups from ConfigNode
            var node = new ConfigNode("SCENARIO");
            var hiddenNode = node.AddNode("HIDDEN_GROUPS");
            hiddenNode.AddValue("group", "HiddenA");
            hiddenNode.AddValue("group", "HiddenB");

            GroupHierarchyStore.LoadHiddenGroups(node);

            Assert.Equal(2, GroupHierarchyStore.hiddenGroups.Count);
            Assert.Contains("HiddenA", GroupHierarchyStore.hiddenGroups);
            Assert.Contains("HiddenB", GroupHierarchyStore.hiddenGroups);
        }

        [Fact]
        public void HiddenGroups_LoadHiddenGroups_NoNode_ClearsSet()
        {
            // Bug: stale hidden groups survive when save file has no HIDDEN_GROUPS node
            GroupHierarchyStore.hiddenGroups.Add("Stale");

            var node = new ConfigNode("SCENARIO");
            // No HIDDEN_GROUPS node

            GroupHierarchyStore.LoadHiddenGroups(node);

            Assert.Empty(GroupHierarchyStore.hiddenGroups);
        }

        [Fact]
        public void HiddenGroups_LoadHiddenGroups_SkipsEmptyStrings()
        {
            // Bug: empty string entry in HIDDEN_GROUPS node pollutes the set
            var node = new ConfigNode("SCENARIO");
            var hiddenNode = node.AddNode("HIDDEN_GROUPS");
            hiddenNode.AddValue("group", "Valid");
            hiddenNode.AddValue("group", "");
            hiddenNode.AddValue("group", "AlsoValid");

            GroupHierarchyStore.LoadHiddenGroups(node);

            Assert.Equal(2, GroupHierarchyStore.hiddenGroups.Count);
            Assert.Contains("Valid", GroupHierarchyStore.hiddenGroups);
            Assert.Contains("AlsoValid", GroupHierarchyStore.hiddenGroups);
            Assert.DoesNotContain("", GroupHierarchyStore.hiddenGroups);
        }

        // A folder is the per-mission abstraction: every launch gets its own folder,
        // including single-recording launches.
        [Fact]
        public void CommitTree_SingleRecordingLaunch_GetsItsOwnMissionFolder()
        {
            var root = MakeTreeRecording("solo", "GDLV3", "tree-solo");
            var tree = new RecordingTree
            {
                Id = "tree-solo",
                TreeName = "GDLV3",
                RootRecordingId = root.RecordingId,
                Recordings = new Dictionary<string, Recording>
                {
                    [root.RecordingId] = root
                }
            };

            TreeCommitService.CommitTree(tree);

            Assert.NotNull(root.RecordingGroups);
            Assert.Single(root.RecordingGroups);
            Assert.Equal("GDLV3", root.RecordingGroups[0]);
        }

        [Fact]
        public void CommitTree_SecondSameNamedSingleRecordingLaunch_GetsDistinctFolder()
        {
            var first = MakeTreeRecording("first", "GDLV3", "tree-first");
            TreeCommitService.CommitTree(new RecordingTree
            {
                Id = "tree-first",
                TreeName = "GDLV3",
                RootRecordingId = first.RecordingId,
                Recordings = new Dictionary<string, Recording> { [first.RecordingId] = first }
            });

            var second = MakeTreeRecording("second", "GDLV3", "tree-second");
            TreeCommitService.CommitTree(new RecordingTree
            {
                Id = "tree-second",
                TreeName = "GDLV3",
                RootRecordingId = second.RecordingId,
                Recordings = new Dictionary<string, Recording> { [second.RecordingId] = second }
            });

            // Two single-recording launches of the same craft are distinct missions,
            // so they get distinct folders rather than collapsing into one group.
            Assert.Equal("GDLV3", first.RecordingGroups[0]);
            Assert.Equal("GDLV3 #2", second.RecordingGroups[0]);
        }

        // Orphan-adoption PID fallback must require a real time overlap, not the old
        // +/-60s containment that folded a distinct earlier mission (which reused the
        // same vessel PID) into a later mission's group.
        [Fact]
        public void AdoptionTimeRangeOverlaps_SeparateEarlierMission_DoesNotMatch()
        {
            // Regression repro: prior GDLV3 flight [18,41] vs new GDLV3 tree
            // [57.78, 87.82]; the prior mission ends ~16s before the new tree begins.
            bool overlaps = RecordingGroupStore.AdoptionTimeRangeOverlaps(
                18.06, 41.22, 57.78, 87.82, 2.0);

            Assert.False(overlaps);
        }

        [Fact]
        public void AdoptionTimeRangeOverlaps_SeparateLaterMission_DoesNotMatch()
        {
            bool overlaps = RecordingGroupStore.AdoptionTimeRangeOverlaps(
                200.0, 260.0, 57.78, 87.82, 2.0);

            Assert.False(overlaps);
        }

        [Fact]
        public void AdoptionTimeRangeOverlaps_ContiguousPrefixSegment_Matches()
        {
            // A split segment committed standalone before the tree ends exactly where
            // the tree's first recorded section begins.
            bool overlaps = RecordingGroupStore.AdoptionTimeRangeOverlaps(
                40.0, 57.78, 57.78, 87.82, 2.0);

            Assert.True(overlaps);
        }

        [Fact]
        public void AdoptionTimeRangeOverlaps_FrameGapWithinTolerance_Matches()
        {
            // One-frame gap between segment end and tree start stays within tolerance.
            bool overlaps = RecordingGroupStore.AdoptionTimeRangeOverlaps(
                40.0, 57.74, 57.78, 87.82, 2.0);

            Assert.True(overlaps);
        }

        [Fact]
        public void AdoptionTimeRangeOverlaps_OverlappingRanges_Matches()
        {
            bool overlaps = RecordingGroupStore.AdoptionTimeRangeOverlaps(
                50.0, 70.0, 57.78, 87.82, 2.0);

            Assert.True(overlaps);
        }
    }
}
