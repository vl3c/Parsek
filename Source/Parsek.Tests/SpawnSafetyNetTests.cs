using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for bug #114 fixes: non-leaf tree spawn suppression safety net,
    /// snapshot situation unsafe check, and crew stripping for destroyed vessels.
    /// </summary>
    [Collection("Sequential")]
    public class SpawnSafetyNetTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly object originalFlightGlobalsBodies;
        private readonly LiveVesselSnapshot.ResolveBodyNameByIndexDelegate originalBodyNameResolver;
        private readonly LiveVesselSnapshot.ResolveBodyByNameDelegate originalBodyResolver;
        private readonly LiveVesselSnapshot.ResolveBodyIndexDelegate originalBodyIndexResolver;

        public SpawnSafetyNetTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            originalBodyNameResolver = LiveVesselSnapshot.BodyNameResolverForTesting;
            originalBodyResolver = LiveVesselSnapshot.BodyResolverForTesting;
            originalBodyIndexResolver = LiveVesselSnapshot.BodyIndexResolverForTesting;
            originalFlightGlobalsBodies = typeof(FlightGlobals)
                .GetField("bodies", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetValue(null);
        }

        public void Dispose()
        {
            LiveVesselSnapshot.BodyNameResolverForTesting = originalBodyNameResolver;
            LiveVesselSnapshot.BodyResolverForTesting = originalBodyResolver;
            LiveVesselSnapshot.BodyIndexResolverForTesting = originalBodyIndexResolver;
            typeof(FlightGlobals)
                .GetField("bodies", BindingFlags.Static | BindingFlags.NonPublic)
                ?.SetValue(null, originalFlightGlobalsBodies);
            TestBodyRegistry.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
        }

        #region IsNonLeafInCommittedTree

        [Fact]
        public void IsNonLeafInCommittedTree_ParentOfBranchPoint_ReturnsTrue()
        {
            // Build a committed tree where "root-rec" is a parent of a branch point
            var tree = new RecordingTree
            {
                Id = "tree-1",
                TreeName = "CrashTree",
                RootRecordingId = "root-rec"
            };

            var rootRec = new Recording
            {
                RecordingId = "root-rec",
                TreeId = "tree-1",
                VesselPersistentId = 100,
                // Simulate the bug: ChildBranchPointId is null (not set)
                ChildBranchPointId = null
            };

            var childRec = new Recording
            {
                RecordingId = "child-rec",
                TreeId = "tree-1",
                VesselPersistentId = 100,
                ParentBranchPointId = "bp-1"
            };

            var bp = new BranchPoint
            {
                Id = "bp-1",
                Type = BranchPointType.Breakup,
                UT = 78.0
            };
            bp.ParentRecordingIds.Add("root-rec");
            bp.ChildRecordingIds.Add("child-rec");

            tree.Recordings["root-rec"] = rootRec;
            tree.Recordings["child-rec"] = childRec;
            tree.BranchPoints.Add(bp);

            RecordingStore.AddRecordingWithTreeForTesting(rootRec);
            RecordingStore.AddRecordingWithTreeForTesting(childRec);
            RecordingStore.CommittedTrees.Add(tree);

            bool result = GhostPlaybackLogic.IsNonLeafInCommittedTree(rootRec);

            Assert.True(result);
            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") &&
                l.Contains("IsNonLeafInTree") &&
                l.Contains("root-rec") &&
                l.Contains("safety net triggered"));
        }

        [Fact]
        public void IsNonLeafInCommittedTree_LeafRecording_ReturnsFalse()
        {
            var tree = new RecordingTree
            {
                Id = "tree-2",
                TreeName = "SimpleTree",
                RootRecordingId = "root-rec"
            };

            var leafRec = new Recording
            {
                RecordingId = "leaf-rec",
                TreeId = "tree-2",
                VesselPersistentId = 200,
                ChildBranchPointId = null
            };

            // No branch point references leaf-rec as parent
            tree.Recordings["leaf-rec"] = leafRec;
            RecordingStore.AddRecordingWithTreeForTesting(leafRec);
            RecordingStore.CommittedTrees.Add(tree);

            bool result = GhostPlaybackLogic.IsNonLeafInCommittedTree(leafRec);

            Assert.False(result);
        }

        [Fact]
        public void IsNonLeafInCommittedTree_StandaloneRecording_ReturnsFalse()
        {
            // Recording without TreeId — standalone, not in any tree
            var standalone = new Recording
            {
                RecordingId = "standalone-1",
                TreeId = null,
                VesselPersistentId = 300
            };

            bool result = GhostPlaybackLogic.IsNonLeafInCommittedTree(standalone);

            Assert.False(result);
        }

        [Fact]
        public void IsNonLeafInCommittedTree_EmptyRecordingId_ReturnsFalse()
        {
            var rec = new Recording
            {
                RecordingId = "",
                TreeId = "tree-x"
            };

            bool result = GhostPlaybackLogic.IsNonLeafInCommittedTree(rec);

            Assert.False(result);
        }

        [Fact]
        public void IsNonLeafInCommittedTree_TreeNotCommitted_ReturnsFalse()
        {
            // Recording references a tree that is not in CommittedTrees
            var rec = new Recording
            {
                RecordingId = "orphan-rec",
                TreeId = "nonexistent-tree"
            };

            bool result = GhostPlaybackLogic.IsNonLeafInCommittedTree(rec);

            Assert.False(result);
        }

        #endregion

        #region IsSnapshotSituationUnsafe

        [Fact]
        public void IsSnapshotSituationUnsafe_Flying_ReturnsTrue()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            Assert.True(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_SubOrbital_ReturnsTrue()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "SUB_ORBITAL");

            Assert.True(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_Landed_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");

            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_Orbiting_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");

            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_Splashed_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "SPLASHED");

            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_Prelaunch_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "PRELAUNCH");

            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_NullSnapshot_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(null));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_NoSitField_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            // No sit field at all
            Assert.False(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        [Fact]
        public void IsSnapshotSituationUnsafe_CaseInsensitive()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "flying");

            Assert.True(GhostPlaybackLogic.IsSnapshotSituationUnsafe(snapshot));
        }

        #endregion

        #region ShouldSpawnAtRecordingEnd — Snapshot Situation Suppression

        [Fact]
        public void ShouldSpawn_FlyingSnapshot_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null // No terminal state set
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("snapshot situation unsafe", reason);
        }

        [Fact]
        public void ShouldSpawn_SubOrbitalSnapshot_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "SUB_ORBITAL");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("snapshot situation unsafe", reason);
        }

        [Fact]
        public void ShouldSpawn_LandedSnapshot_NoTerminalState_Allowed()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_LandedTerminalWithSnapshot_CanSpawn()
        {
            var rec = new Recording
            {
                RecordingId = "ghost_spawn_2",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Landed
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false,
                treeContext: null);

            Assert.True(needsSpawn);
        }

        // -------------------------------------------------------------------
        // The UN-FINALIZED situation gate (2026-08-29). The IsSpawnableTerminal
        // rejection lives inside `TerminalStateValue.HasValue`, so a recording with
        // no terminal state never reached it, and the only other situation check
        // knows FLYING/SUB_ORBITAL. ESCAPING and DOCKED therefore read as spawnable
        // on the un-finalized path while the Finalized route ghost-onlys them by
        // design. That population went live when the outside-FLIGHT auto-commit
        // started committing Limbo resume-stashes at fidelity.
        // -------------------------------------------------------------------

        [Theory]
        [InlineData("ESCAPING", "SubOrbital")]
        [InlineData("DOCKED", "Docked")]
        public void ShouldSpawn_UnfinalizedRecording_NonSpawnableSituation_ReturnsFalse(
            string sit, string expectedMirroredTerminal)
        {
            // The concrete case: an interplanetary probe on an escape trajectory,
            // quickloaded and then left in FLIGHT. Its snapshot is PRESERVED by the
            // auto-commit (the promise is never to destroy one), but it must not be
            // spawn-eligible - the Finalized route would have stamped SubOrbital.
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", sit);

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null,
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("unfinalized recording, snapshot situation maps to", reason);
            Assert.Contains(expectedMirroredTerminal, reason);
        }

        [Theory]
        [InlineData("ORBITING")]
        [InlineData("LANDED")]
        [InlineData("SPLASHED")]
        [InlineData("PRELAUNCH")]
        public void ShouldSpawn_UnfinalizedRecording_SpawnableSituation_StillAllowed(string sit)
        {
            // The other half of the same table: the gate must not over-reach. These
            // four are exactly the situations whose mirrored terminal is spawnable.
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", sit);

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null,
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("NOT_A_SITUATION")]
        public void UnfinalizedRecording_AbsentSit_IsUnchangedByDesign(string sit)
        {
            // DELIBERATE SCOPE BOUNDARY, pinned so it cannot drift silently either
            // way. An absent or unrecognised `sit` is NO EVIDENCE, and the gate leaves
            // it on the pre-2026-08-29 answer rather than tightening to "reject on no
            // evidence". Every real snapshot carries the field (ProtoVessel.Save writes
            // it), so the population without one is synthetic fixtures - 16 cells
            // across 5 files pin the current answer, `MergeDialogVesselTests.
            // CanPersistVessel_NullTerminalState_ReturnsTrue` by name. Tightening it is
            // a separable change with its own blast radius and no demonstrated
            // reachable case.
            var snapshot = new ConfigNode("VESSEL");
            if (sit != null)
                snapshot.AddValue("sit", sit);

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = null,
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Fact]
        public void SituationNameMapping_MirrorsDetermineTerminalState()
        {
            // THE DRIFT GUARD, and the reason the mapping is safe to duplicate at all.
            // GhostPlaybackLogic.TryMapSituationNameToTerminalState is keyed by the
            // situation NAME (all an un-finalized recording's snapshot carries) and
            // RecordingTree.DetermineTerminalState by its INT value (what the finalize
            // path reads off a live vessel). Walking KSP's own enum means a situation
            // added to one and not the other reds here rather than silently diverging
            // the two routes' spawn decisions.
            foreach (Vessel.Situations situation in
                     Enum.GetValues(typeof(Vessel.Situations)))
            {
                TerminalState mapped;
                bool ok = GhostPlaybackLogic.TryMapSituationNameToTerminalState(
                    situation.ToString(), out mapped);

                Assert.True(ok,
                    $"situation {situation} is not in the name-keyed mapping table");
                Assert.Equal(
                    RecordingTree.DetermineTerminalState((int)situation),
                    mapped);
            }
        }

        [Fact]
        public void ShouldSpawn_FlyingSnapshot_TerminalOrbiting_Allowed()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Fact]
        public void ShouldSpawn_FlyingSnapshot_TerminalLanded_Allowed()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Fact]
        public void ShouldSpawn_FlyingSnapshot_TerminalSplashed_Allowed()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Splashed
            };

            var (needsSpawn, _) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
        }

        [Fact]
        public void ShouldSpawn_FlyingSnapshot_TerminalDestroyed_Blocked()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Destroyed
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("terminal state Destroyed", reason);
        }

        #endregion

        #region ShouldSpawnAtRecordingEnd — Non-Leaf Safety Net

        [Fact]
        public void ShouldSpawn_NonLeafInTree_NullChildBranchPointId_ReturnsFalse()
        {
            // Tree where root has children but ChildBranchPointId is null (the bug)
            var tree = new RecordingTree
            {
                Id = "tree-crash",
                TreeName = "CrashTree",
                RootRecordingId = "root-rec"
            };

            var rootRec = new Recording
            {
                RecordingId = "root-rec",
                TreeId = "tree-crash",
                VesselPersistentId = 100,
                VesselSnapshot = new ConfigNode("VESSEL"),
                ChildBranchPointId = null // Bug: not set
            };

            var bp = new BranchPoint
            {
                Id = "bp-crash",
                Type = BranchPointType.Breakup,
                UT = 78.0
            };
            bp.ParentRecordingIds.Add("root-rec");
            bp.ChildRecordingIds.Add("child-rec");

            tree.Recordings["root-rec"] = rootRec;
            tree.BranchPoints.Add(bp);
            RecordingStore.CommittedTrees.Add(tree);

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rootRec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("non-leaf in tree", reason);
        }

        [Fact]
        public void ShouldSpawn_NonLeafInTree_NullChildBranchPointId_StillReturnsFalse()
        {
            // Safety net catches non-leaf even when ChildBranchPointId is null.
            var tree = new RecordingTree
            {
                Id = "tree-splash",
                TreeName = "SplashTree",
                RootRecordingId = "root-rec"
            };

            var rootRec = new Recording
            {
                RecordingId = "root-rec",
                TreeId = "tree-splash",
                VesselPersistentId = 100,
                VesselSnapshot = new ConfigNode("VESSEL"),
                ChildBranchPointId = null,
                TerminalStateValue = TerminalState.Splashed
            };

            var bp = new BranchPoint
            {
                Id = "bp-splash-break",
                Type = BranchPointType.Breakup,
                UT = 78.0
            };
            bp.ParentRecordingIds.Add("root-rec");
            bp.ChildRecordingIds.Add("child-rec");

            tree.Recordings["root-rec"] = rootRec;
            tree.BranchPoints.Add(bp);
            RecordingStore.CommittedTrees.Add(tree);

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rootRec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("non-leaf in tree", reason);
        }

        [Fact]
        public void ShouldSpawn_NonLeafInPendingTreeContext_NullChildBranchPointId_ReturnsFalse()
        {
            var tree = new RecordingTree
            {
                Id = "tree-pending",
                TreeName = "PendingTree",
                RootRecordingId = "root-rec"
            };

            var rootRec = new Recording
            {
                RecordingId = "root-rec",
                TreeId = "tree-pending",
                VesselPersistentId = 100,
                VesselSnapshot = new ConfigNode("VESSEL"),
                ChildBranchPointId = null,
                TerminalStateValue = TerminalState.Splashed
            };

            var bp = new BranchPoint
            {
                Id = "bp-pending",
                Type = BranchPointType.Breakup,
                UT = 78.0
            };
            bp.ParentRecordingIds.Add("root-rec");
            bp.ChildRecordingIds.Add("child-rec");

            tree.Recordings["root-rec"] = rootRec;
            tree.BranchPoints.Add(bp);

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rootRec, isActiveChainMember: false, tree);

            Assert.False(needsSpawn);
            Assert.Contains("non-leaf in tree", reason);
        }

        #endregion

        #region ShouldStripCrewForSpawn

        [Fact]
        public void ShouldStripCrewForSpawn_Destroyed_ReturnsTrue()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Destroyed };

            Assert.True(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        [Fact]
        public void ShouldStripCrewForSpawn_Landed_ReturnsFalse()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Landed };

            Assert.False(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        [Fact]
        public void ShouldStripCrewForSpawn_Orbiting_ReturnsFalse()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Orbiting };

            Assert.False(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        [Fact]
        public void ShouldStripCrewForSpawn_NullTerminalState_ReturnsFalse()
        {
            var rec = new Recording { TerminalStateValue = null };

            Assert.False(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        [Fact]
        public void ShouldStripCrewForSpawn_Recovered_ReturnsFalse()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Recovered };

            Assert.False(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        [Fact]
        public void ShouldStripCrewForSpawn_SubOrbital_ReturnsFalse()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.SubOrbital };

            Assert.False(VesselSpawner.ShouldStripCrewForSpawn(rec));
        }

        #endregion

        #region StripAllCrewFromSnapshot

        [Fact]
        public void StripAllCrewFromSnapshot_RemovesAllCrew()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part1 = new ConfigNode("PART");
            part1.AddValue("crew", "Jebediah Kerman");
            part1.AddValue("crew", "Bill Kerman");
            var part2 = new ConfigNode("PART");
            part2.AddValue("crew", "Valentina Kerman");
            snapshot.AddNode(part1);
            snapshot.AddNode(part2);

            int removed = VesselSnapshotOps.StripAllCrewFromSnapshot(snapshot);

            Assert.Equal(3, removed);

            // Verify no crew remain
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                Assert.Empty(partNode.GetValues("crew"));
            }
        }

        [Fact]
        public void StripAllCrewFromSnapshot_NoCrew_ReturnsZero()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = new ConfigNode("PART");
            snapshot.AddNode(part);

            int removed = VesselSnapshotOps.StripAllCrewFromSnapshot(snapshot);

            Assert.Equal(0, removed);
        }

        [Fact]
        public void StripAllCrewFromSnapshot_NullSnapshot_ReturnsZero()
        {
            int removed = VesselSnapshotOps.StripAllCrewFromSnapshot(null);

            Assert.Equal(0, removed);
        }

        [Fact]
        public void StripAllCrewFromSnapshot_LogsRemovedCrew()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = new ConfigNode("PART");
            part.AddValue("crew", "Jebediah Kerman");
            snapshot.AddNode(part);

            VesselSnapshotOps.StripAllCrewFromSnapshot(snapshot);

            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") &&
                l.Contains("StripAllCrewFromSnapshot") &&
                l.Contains("Jebediah Kerman"));
        }

        #endregion

        #region ComputeCorrectedSituation (#169)

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithLanded_ReturnsLanded()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Landed);
            Assert.Equal("LANDED", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithSplashed_ReturnsSplashed()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Splashed);
            Assert.Equal("SPLASHED", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_SubOrbitalWithLanded_ReturnsLanded()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("SUB_ORBITAL", TerminalState.Landed);
            Assert.Equal("LANDED", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_SubOrbitalWithSplashed_ReturnsSplashed()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("SUB_ORBITAL", TerminalState.Splashed);
            Assert.Equal("SPLASHED", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithDestroyed_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Destroyed);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithOrbiting_ReturnsOrbiting()
        {
            // Vessel captured during ascent (FLYING) that achieved orbit — correct to ORBITING
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Orbiting);
            Assert.Equal("ORBITING", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithNull_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", null);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_LandedWithLanded_ReturnsNull()
        {
            // Already safe — no correction needed
            string result = VesselSnapshotOps.ComputeCorrectedSituation("LANDED", TerminalState.Landed);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_OrbitingWithLanded_ReturnsNull()
        {
            // ORBITING is not unsafe — no correction needed
            string result = VesselSnapshotOps.ComputeCorrectedSituation("ORBITING", TerminalState.Landed);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_NullSit_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation(null, TerminalState.Landed);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_EmptySit_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("", TerminalState.Landed);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_CaseInsensitive()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("flying", TerminalState.Landed);
            Assert.Equal("LANDED", result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithSubOrbital_ReturnsNull()
        {
            // SubOrbital terminal state should not override — vessel is still in flight
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.SubOrbital);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithDocked_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Docked);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithBoarded_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Boarded);
            Assert.Null(result);
        }

        [Fact]
        public void ComputeCorrectedSituation_FlyingWithRecovered_ReturnsNull()
        {
            string result = VesselSnapshotOps.ComputeCorrectedSituation("FLYING", TerminalState.Recovered);
            Assert.Null(result);
        }

        #endregion

        #region CorrectUnsafeSnapshotSituation (#169)

        [Fact]
        public void CorrectUnsafeSnapshotSituation_FlyingToLanded_CorrectsSitAndFlags()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("landed", "False");
            snapshot.AddValue("splashed", "False");
            snapshot.AddValue("landedAt", "LaunchPad");
            snapshot.AddValue("displaylandedAt", "#autoLOC_6002112");

            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Landed);

            Assert.True(corrected);
            Assert.Equal("LANDED", snapshot.GetValue("sit"));
            Assert.Equal("True", snapshot.GetValue("landed"));
            Assert.Equal("False", snapshot.GetValue("splashed"));
            Assert.Equal(string.Empty, snapshot.GetValue("landedAt"));
            Assert.Equal(string.Empty, snapshot.GetValue("displaylandedAt"));
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_FlyingToSplashed_CorrectsSitAndFlags()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("landed", "False");
            snapshot.AddValue("splashed", "False");
            snapshot.AddValue("landedAt", "LaunchPad");

            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Splashed);

            Assert.True(corrected);
            Assert.Equal("SPLASHED", snapshot.GetValue("sit"));
            Assert.Equal("False", snapshot.GetValue("landed"));
            Assert.Equal("True", snapshot.GetValue("splashed"));
            Assert.Equal(string.Empty, snapshot.GetValue("landedAt"));
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_FlyingToOrbiting_ClearsStaleSiteLabels()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("landed", "False");
            snapshot.AddValue("splashed", "False");
            snapshot.AddValue("landedAt", "LaunchPad");
            snapshot.AddValue("displaylandedAt", "#autoLOC_6002112");

            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Orbiting);

            Assert.True(corrected);
            Assert.Equal("ORBITING", snapshot.GetValue("sit"));
            Assert.Equal("False", snapshot.GetValue("landed"));
            Assert.Equal("False", snapshot.GetValue("splashed"));
            Assert.Equal(string.Empty, snapshot.GetValue("landedAt"));
            Assert.Equal(string.Empty, snapshot.GetValue("displaylandedAt"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_MalformedSnapshotWithoutEndpoint_Rejects()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");

            var rec = new Recording
            {
                VesselName = "Malformed Snapshot",
                VesselSnapshot = snapshot
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test");

            Assert.Null(validated);
            Assert.Contains(logLines, l =>
                l.Contains("Spawn validation failed")
                && l.Contains("Malformed Snapshot"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_NoPartSubnodes_RejectsBeforeMaterialization()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "0");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "No Parts",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test",
                out string rejectionReason);

            Assert.Null(validated);
            Assert.Contains("no PART", rejectionReason);
            Assert.Contains(logLines, l =>
                l.Contains("rejected materialization")
                && l.Contains("no PART")
                && l.Contains("No Parts"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_EmptyVesselSnapshotWithGhostParts_LogsExplicitCounts()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");

            var ghostSnapshot = new ConfigNode("VESSEL");
            ghostSnapshot.AddNode("PART").AddValue("name", "probeCoreOcto");

            var rec = new Recording
            {
                RecordingId = "empty-vessel-with-ghost",
                VesselName = "Surface Continuation",
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = ghostSnapshot,
                TerminalStateValue = TerminalState.Landed
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 158.14,
                logContext: "KSC spawn",
                out string rejectionReason);

            Assert.Null(validated);
            Assert.Contains("no PART", rejectionReason);
            Assert.Contains("terminalState=Landed", rejectionReason);
            Assert.Contains("vesselSnapshotParts=0", rejectionReason);
            Assert.Contains("ghostSnapshotParts=1", rejectionReason);
            Assert.Contains("empty-vessel-with-ghost", rejectionReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") &&
                l.Contains("rejected materialization") &&
                l.Contains("Surface Continuation") &&
                l.Contains("ghostSnapshotParts=1") &&
                l.Contains("terminalState=Landed"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_NonFiniteSurfaceVector_RejectsBeforeMaterialization()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddValue("rot", "NaN,0,0,1");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "0");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "NaN Rotation",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test",
                out string rejectionReason);

            Assert.Null(validated);
            Assert.Contains("rot", rejectionReason);
            Assert.Contains("non-finite", rejectionReason);
            Assert.Contains(logLines, l =>
                l.Contains("rejected materialization")
                && l.Contains("rot")
                && l.Contains("NaN Rotation"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_UnrepairableOrbit_PropagatesAbandonReason()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "-1");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "Unrepairable Orbit",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test",
                out string rejectionReason);

            Assert.Null(validated);
            Assert.Contains("no repair body", rejectionReason);
            Assert.Contains(logLines, l =>
                l.Contains("rejected materialization")
                && l.Contains("Unrepairable Orbit")
                && l.Contains("no repair body"));
        }

        [Fact]
        public void RespawnValidatedRecording_UnrepairableOrbit_AbandonsInsteadOfRetrying()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "-1");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "Retry Guard",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting
            };

            uint pid = VesselSpawner.RespawnValidatedRecording(
                rec,
                "spawn-test",
                currentUT: 123.0);

            Assert.Equal(0u, pid);
            Assert.True(rec.VesselSpawned);
            Assert.True(rec.SpawnAbandoned);
            Assert.Contains(logLines, l =>
                l.Contains("Spawn ABANDONED")
                && l.Contains("Retry Guard")
                && l.Contains("no repair body"));
        }

        [Fact]
        public void AbandonSpawnForInvalidMaterialization_MarksGhostOnlyAndRetrySafe()
        {
            var rec = new Recording
            {
                VesselName = "Bad Terminal",
                SpawnedVesselPersistentId = 1234,
                VesselSpawned = false,
                SpawnAbandoned = false
            };

            VesselSpawner.AbandonSpawnForInvalidMaterialization(
                rec,
                "spawn-test",
                "snapshot contains no PART subnodes");

            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.True(rec.VesselSpawned);
            Assert.True(rec.SpawnAbandoned);
            Assert.Contains(logLines, l =>
                l.Contains("Spawn ABANDONED")
                && l.Contains("Bad Terminal")
                && l.Contains("no PART"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_PersistedEndpointBodyMismatchWithoutCoordinates_Rejects()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;
            LiveVesselSnapshot.BodyIndexResolverForTesting = TestBodyRegistry.ResolveBodyIndex;

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("REF", "0");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "Endpoint Mismatch",
                VesselSnapshot = snapshot,
                EndpointPhase = RecordingEndpointPhase.SurfacePosition,
                EndpointBodyName = "Mun"
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test");

            Assert.Null(validated);
            Assert.Contains(logLines, l =>
                l.Contains("Spawn validation failed")
                && l.Contains("Endpoint Mismatch"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_SurfaceTerminalWithStaleOrbit_UsesEndpointSurfaceRepair()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;
            LiveVesselSnapshot.BodyIndexResolverForTesting = TestBodyRegistry.ResolveBodyIndex;

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "0");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "Surface Repair",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                TerminalOrbitBody = "Mun",
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitEccentricity = 0.02,
                TerminalOrbitInclination = 4.0,
                TerminalOrbitLAN = 11.0,
                TerminalOrbitArgumentOfPeriapsis = 22.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.7,
                TerminalOrbitEpoch = 350.0,
                EndpointPhase = RecordingEndpointPhase.TerminalPosition,
                EndpointBodyName = "Mun",
                TerminalPosition = new SurfacePosition
                {
                    body = "Mun",
                    latitude = 4.0,
                    longitude = 5.0,
                    altitude = 6.0
                }
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test");

            Assert.NotNull(validated);
            Assert.Equal("4", validated.GetValue("lat"));
            Assert.Equal("5", validated.GetValue("lon"));
            Assert.Equal("6", validated.GetValue("alt"));
            ConfigNode repairedOrbit = validated.GetNode("ORBIT");
            Assert.NotNull(repairedOrbit);
            Assert.Equal("0", repairedOrbit.GetValue("SMA"));
            Assert.Equal("1", repairedOrbit.GetValue("ECC"));
            Assert.Equal("1", repairedOrbit.GetValue("REF"));
            Assert.Contains(logLines, l =>
                l.Contains("using endpoint surface coordinates")
                && l.Contains("Surface Repair"));
        }

        [Fact]
        public void BuildValidatedRespawnSnapshot_SurfaceTerminalWithSameBodyStaleOrbit_UsesSnapshotSurfaceRepair()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;
            LiveVesselSnapshot.BodyIndexResolverForTesting = TestBodyRegistry.ResolveBodyIndex;

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("SMA", "700000");
            orbitNode.AddValue("ECC", "0.01");
            orbitNode.AddValue("INC", "0.0");
            orbitNode.AddValue("LPE", "0.0");
            orbitNode.AddValue("LAN", "0.0");
            orbitNode.AddValue("MNA", "0.0");
            orbitNode.AddValue("EPH", "100.0");
            orbitNode.AddValue("REF", "1");
            snapshot.AddNode(orbitNode);

            var rec = new Recording
            {
                VesselName = "Snapshot Surface Repair",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed
            };

            ConfigNode validated = VesselSpawner.BuildValidatedRespawnSnapshot(
                rec,
                currentUT: 123.0,
                logContext: "spawn-test");

            Assert.NotNull(validated);
            Assert.Equal("1.0", validated.GetValue("lat"));
            Assert.Equal("2.0", validated.GetValue("lon"));
            Assert.Equal("3.0", validated.GetValue("alt"));
            ConfigNode repairedOrbit = validated.GetNode("ORBIT");
            Assert.NotNull(repairedOrbit);
            Assert.Equal("0", repairedOrbit.GetValue("SMA"));
            Assert.Equal("1", repairedOrbit.GetValue("ECC"));
            Assert.Equal("1", repairedOrbit.GetValue("REF"));
            Assert.Contains(logLines, l =>
                l.Contains("using snapshot surface coordinates")
                && l.Contains("Snapshot Surface Repair"));
        }

        [Fact]
        public void TryGetSnapshotReferenceBodyName_UsesResolverOverride()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;

            var snapshot = new ConfigNode("VESSEL");
            var orbitNode = new ConfigNode("ORBIT");
            orbitNode.AddValue("REF", "1");
            snapshot.AddNode(orbitNode);

            Assert.True(LiveVesselSnapshot.TryGetSnapshotReferenceBodyName(snapshot, out string bodyName));
            Assert.Equal("Mun", bodyName);
        }

        [Fact]
        public void TryResolveBodyByName_UsesResolverOverride()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;

            Assert.True(LiveVesselSnapshot.TryResolveBodyByName("Mun", out CelestialBody body));
            Assert.NotNull(body);
            Assert.Equal("Mun", body.bodyName);
        }

        [Fact]
        public void ResolveBodyIndex_UsesResolverOverride()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;
            LiveVesselSnapshot.BodyIndexResolverForTesting = TestBodyRegistry.ResolveBodyIndex;

            Assert.True(LiveVesselSnapshot.TryResolveBodyByName("Mun", out CelestialBody body));
            Assert.True(InvokeTryResolveBodyIndex(body, out int index));
            Assert.Equal(1, index);
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_LandedSnapshot_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");

            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Landed);

            Assert.False(corrected);
            Assert.Equal("LANDED", snapshot.GetValue("sit"));
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_NullSnapshot_ReturnsFalse()
        {
            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(null, TerminalState.Landed);

            Assert.False(corrected);
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_NullTerminal_ReturnsFalse()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");

            bool corrected = VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, null);

            Assert.False(corrected);
            Assert.Equal("FLYING", snapshot.GetValue("sit"));
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_Logs_Correction()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("landed", "False");
            snapshot.AddValue("splashed", "False");

            VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Landed);

            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") &&
                l.Contains("FLYING") &&
                l.Contains("LANDED") &&
                l.Contains("#169"));
        }

        [Fact]
        public void CorrectUnsafeSnapshotSituation_NoLogWhenNotCorrected()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");

            VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Landed);

            Assert.DoesNotContain(logLines, l => l.Contains("#169"));
        }

        #endregion

        #region Recorded terminal orbit spawn state (#353)

        [Fact]
        public void ShouldUseRecordedTerminalOrbitSpawnState_OrbitingRecording_ReturnsTrue()
        {
            var rec = new Recording
            {
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0
            };

            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
        }

        [Fact]
        public void ShouldUseRecordedTerminalOrbitSpawnState_OrbitingEva_ReturnsTrue()
        {
            // GC-5: an EVA kerbal that ended Orbiting spawns from his recorded terminal orbit
            // propagated to the spawn UT, like his capsule, not from the body-fixed endpoint.
            var rec = new Recording
            {
                VesselName = "Jebediah Kerman",
                EvaCrewName = "Jebediah Kerman",
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0
            };

            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
        }

        [Fact]
        public void ShouldUseRecordedTerminalOrbitSpawnState_MissingOrbitData_ReturnsFalse()
        {
            var rec = new Recording
            {
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 0.0
            };
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));

            rec.TerminalOrbitSemiMajorAxis = 700000.0;
            rec.TerminalOrbitBody = null;
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));

            // An orbiting EVA with no orbit data keeps the endpoint path too.
            rec.EvaCrewName = "Jebediah Kerman";
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));

            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(null));
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        [InlineData(TerminalState.SubOrbital)]
        public void ShouldUseRecordedTerminalOrbitSpawnState_NonOrbitingEva_ReturnsFalse(TerminalState terminal)
        {
            // Stale orbit fields on a surface or suborbital EVA never pick the orbit route.
            var rec = new Recording
            {
                EvaCrewName = "Jebediah Kerman",
                TerminalStateValue = terminal,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0
            };

            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
        }

        [Fact]
        public void ResolveEndOfRecordingCollisionExemptPid_OrbitingEvaOnOrbitPath_ExemptsParent()
        {
            // T57 still holds on the orbit route: the kerbal floating beside his capsule
            // exempts the capsule from his spawn's collision check.
            string treeId = "gc5-tree";
            var tree = new RecordingTree { Id = treeId, TreeName = "Orbiter", RootRecordingId = "capsule" };
            tree.Recordings["capsule"] = new Recording
            {
                RecordingId = "capsule",
                TreeId = treeId,
                VesselName = "Orbiter",
                VesselPersistentId = 4242u
            };
            var eva = new Recording
            {
                RecordingId = "jeb",
                TreeId = treeId,
                VesselName = "Jebediah Kerman",
                EvaCrewName = "Jebediah Kerman",
                ParentRecordingId = "capsule",
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0
            };
            tree.Recordings["jeb"] = eva;
            RecordingStore.AddCommittedTreeForTesting(tree);

            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(eva));
            Assert.Equal(4242u, VesselSpawner.ResolveEndOfRecordingCollisionExemptPid(eva));

            // A non-EVA member of the same tree exempts nothing.
            Assert.Equal(0u, VesselSpawner.ResolveEndOfRecordingCollisionExemptPid(tree.Recordings["capsule"]));
            Assert.Equal(0u, VesselSpawner.ResolveEndOfRecordingCollisionExemptPid(null));
        }

        [Fact]
        public void TerminalOrbitSpawnSafety_SafePropagatedOrbit_SpawnsNow()
        {
            var decision = TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude: 120000.0,
                atmosphereDepth: 70000.0,
                safetyMargin: TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude: 85000.0,
                apoapsisAltitude: 180000.0,
                maxTerrainAltitude: 0.0,
                deletionAltitude: OrbitClearanceTestValues.KerbinDeletionAltitude);

            Assert.Equal(TerminalOrbitSpawnSafetyAction.SpawnNow, decision.Action);
            Assert.Equal(TerminalOrbitSpawnSafety.ReasonAboveSafeAltitude, decision.ReasonCode);
            Assert.Equal(75000.0, decision.SafeAltitude, 10);
        }

        [Fact]
        public void TerminalOrbitSpawnSafety_CurrentInMarginBand_Defers()
        {
            var decision = TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude: 72500.0,
                atmosphereDepth: 70000.0,
                safetyMargin: TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude: 71000.0,
                apoapsisAltitude: 125000.0,
                maxTerrainAltitude: 0.0,
                deletionAltitude: OrbitClearanceTestValues.KerbinDeletionAltitude);

            Assert.Equal(TerminalOrbitSpawnSafetyAction.DeferUntilSafe, decision.Action);
            Assert.Equal(TerminalOrbitSpawnSafety.ReasonCurrentAltitudeBelowSafeAltitude, decision.ReasonCode);
        }

        [Fact]
        public void TerminalOrbitSpawnSafety_CurrentInsideAtmosphereWithPeriapsisInside_Refuses()
        {
            // The pre-ruling shape (vessel at 16.9 km, periapsis 16 km) used to defer. A periapsis
            // inside the atmosphere is a decaying flight: commit calls it SubOrbital and the spawn
            // check refuses it on the same periapsis line rather than waiting for it to climb.
            var decision = TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude: 16909.4,
                atmosphereDepth: 70000.0,
                safetyMargin: TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude: 16000.0,
                apoapsisAltitude: 125000.0,
                maxTerrainAltitude: 0.0,
                deletionAltitude: OrbitClearanceTestValues.KerbinDeletionAltitude);

            Assert.Equal(TerminalOrbitSpawnSafetyAction.CannotSpawnSafely, decision.Action);
            Assert.Equal(TerminalOrbitSpawnSafety.ReasonPeriapsisBelowSafeAltitude, decision.ReasonCode);
        }

        [Fact]
        public void TerminalOrbitSpawnSafety_UnsafePeriapsis_CannotSpawnSafely()
        {
            // Periapsis under the deletion altitude (owner ruling Q3 moved the line there from
            // the atmosphere top, so a 48 km periapsis would now spawn).
            var decision = TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude: 103780.5,
                atmosphereDepth: 70000.0,
                safetyMargin: TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude: 18000.0,
                apoapsisAltitude: 125000.0,
                maxTerrainAltitude: 0.0,
                deletionAltitude: OrbitClearanceTestValues.KerbinDeletionAltitude);

            Assert.Equal(TerminalOrbitSpawnSafetyAction.CannotSpawnSafely, decision.Action);
            Assert.Equal(TerminalOrbitSpawnSafety.ReasonPeriapsisBelowSafeAltitude, decision.ReasonCode);
            Assert.Contains("periapsis", decision.Reason);
        }

        [Fact]
        public void TerminalOrbitSpawnSafety_AirlessLowOrbit_DoesNotApplyAtmosphereMargin()
        {
            var decision = TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude: 3000.0,
                atmosphereDepth: 0.0,
                safetyMargin: TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude: 2500.0,
                apoapsisAltitude: 12000.0,
                maxTerrainAltitude: 0.0,
                deletionAltitude: 0.0);

            Assert.Equal(TerminalOrbitSpawnSafetyAction.SpawnNow, decision.Action);
            Assert.Equal(0.0, decision.SafeAltitude, 10);
        }

        [Fact]
        public void TryGetEndpointAlignedRecordedOrbitSeedForSpawn_PrefersTerminalOrbitMatchingEndpointBody()
        {
            var rec = new Recording
            {
                TerminalOrbitBody = "Mun",
                TerminalOrbitInclination = 3.0,
                TerminalOrbitEccentricity = 0.02,
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitLAN = 10.0,
                TerminalOrbitArgumentOfPeriapsis = 20.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.5,
                TerminalOrbitEpoch = 400.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 450.0, bodyName = "Mun" }
                }
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0,
                endUT = 300.0,
                inclination = 1.0,
                eccentricity = 0.3,
                semiMajorAxis = 1200000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 0.1,
                epoch = 200.0,
                bodyName = "Kerbin"
            });

            Assert.True(VesselSpawner.TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out double inclination,
                out double eccentricity,
                out double semiMajorAxis,
                out double lan,
                out double argumentOfPeriapsis,
                out double meanAnomalyAtEpoch,
                out double epoch,
                out string bodyName));

            Assert.Equal("Mun", bodyName);
            Assert.Equal(250000.0, semiMajorAxis, 10);
            Assert.Equal(3.0, inclination, 10);
            Assert.Equal(0.5, meanAnomalyAtEpoch, 10);
        }

        [Fact]
        public void TryGetEndpointAlignedRecordedOrbitSeedForSpawn_PrefersLastMatchingSegmentWhenEndpointUsesOrbitSegments()
        {
            var rec = new Recording
            {
                TerminalOrbitBody = "Mun",
                TerminalOrbitInclination = 3.0,
                TerminalOrbitEccentricity = 0.02,
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitLAN = 10.0,
                TerminalOrbitArgumentOfPeriapsis = 20.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.5,
                TerminalOrbitEpoch = 400.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 250.0, bodyName = "Mun" }
                }
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 250.0,
                endUT = 450.0,
                inclination = 4.0,
                eccentricity = 0.01,
                semiMajorAxis = 260000.0,
                longitudeOfAscendingNode = 11.0,
                argumentOfPeriapsis = 22.0,
                meanAnomalyAtEpoch = 0.7,
                epoch = 350.0,
                bodyName = "Mun"
            });

            Assert.True(VesselSpawner.TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out double inclination,
                out double eccentricity,
                out double semiMajorAxis,
                out double lan,
                out double argumentOfPeriapsis,
                out double meanAnomalyAtEpoch,
                out double epoch,
                out string bodyName));

            Assert.Equal("Mun", bodyName);
            Assert.Equal(260000.0, semiMajorAxis, 10);
            Assert.Equal(4.0, inclination, 10);
            Assert.Equal(0.7, meanAnomalyAtEpoch, 10);
        }

        [Fact]
        public void TryGetEndpointAlignedRecordedOrbitSeedForSpawn_UsesLastSegmentMatchingEndpointBody()
        {
            var rec = new Recording
            {
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 1200000.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 450.0, bodyName = "Mun" }
                }
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0,
                endUT = 300.0,
                inclination = 1.0,
                eccentricity = 0.3,
                semiMajorAxis = 1200000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 0.1,
                epoch = 200.0,
                bodyName = "Kerbin"
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 300.0,
                endUT = 450.0,
                inclination = 4.0,
                eccentricity = 0.01,
                semiMajorAxis = 260000.0,
                longitudeOfAscendingNode = 11.0,
                argumentOfPeriapsis = 22.0,
                meanAnomalyAtEpoch = 0.7,
                epoch = 350.0,
                bodyName = "Mun"
            });

            Assert.True(VesselSpawner.TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out double inclination,
                out double eccentricity,
                out double semiMajorAxis,
                out double lan,
                out double argumentOfPeriapsis,
                out double meanAnomalyAtEpoch,
                out double epoch,
                out string bodyName));

            Assert.Equal("Mun", bodyName);
            Assert.Equal(260000.0, semiMajorAxis, 10);
            Assert.Equal(4.0, inclination, 10);
            Assert.Equal(0.7, meanAnomalyAtEpoch, 10);
        }

        [Fact]
        public void TryGetEndpointAlignedRecordedOrbitSeedForSpawn_ReturnsFalseWhenNoOrbitSeedMatchesEndpointBody()
        {
            var rec = new Recording
            {
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 1200000.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 450.0, bodyName = "Mun" }
                }
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0,
                endUT = 450.0,
                inclination = 1.0,
                eccentricity = 0.3,
                semiMajorAxis = 1200000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 0.1,
                epoch = 200.0,
                bodyName = "Kerbin"
            });

            Assert.False(VesselSpawner.TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _));
        }

        [Fact]
        public void TryGetEndpointAlignedRecordedOrbitSeedForSpawn_SurfaceTerminalDoesNotReuseStaleTerminalOrbit()
        {
            var rec = new Recording
            {
                TerminalStateValue = TerminalState.Landed,
                TerminalOrbitBody = "Mun",
                TerminalOrbitInclination = 3.0,
                TerminalOrbitEccentricity = 0.02,
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitLAN = 10.0,
                TerminalOrbitArgumentOfPeriapsis = 20.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.5,
                TerminalOrbitEpoch = 400.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 450.0, bodyName = "Mun" }
                }
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0,
                endUT = 300.0,
                inclination = 1.0,
                eccentricity = 0.3,
                semiMajorAxis = 1200000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 0.1,
                epoch = 200.0,
                bodyName = "Kerbin"
            });

            Assert.False(VesselSpawner.TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("TryGetTerminalOrbitAlignedOrbitDecision")
                && l.Contains("rejected terminal-orbit match"));
        }

        #endregion

        #region NormalizeOrbitalSpawnMetadata (#353)

        [Fact]
        public void NormalizeOrbitalSpawnMetadata_RewritesPackedAscentFields()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("hgt", "12521.6553");
            snapshot.AddValue("distanceTraveled", "8210.7499948265686");
            snapshot.AddValue("PQSMin", "2");
            snapshot.AddValue("PQSMax", "10");
            snapshot.AddValue("altDispState", "ASL");
            snapshot.AddValue("skipGroundPositioning", "True");
            snapshot.AddValue("skipGroundPositioningForDroppedPart", "True");
            snapshot.AddValue("vesselSpawning", "True");
            snapshot.AddValue("lastUT", "74.220361328121982");

            VesselSnapshotOps.NormalizeOrbitalSpawnMetadata(snapshot, 1323814.6578770601);

            Assert.Equal("-1", snapshot.GetValue("hgt"));
            Assert.Equal("0", snapshot.GetValue("distanceTraveled"));
            Assert.Equal("0", snapshot.GetValue("PQSMin"));
            Assert.Equal("0", snapshot.GetValue("PQSMax"));
            Assert.Equal("DEFAULT", snapshot.GetValue("altDispState"));
            Assert.Equal("False", snapshot.GetValue("skipGroundPositioning"));
            Assert.Equal("False", snapshot.GetValue("skipGroundPositioningForDroppedPart"));
            Assert.Equal("False", snapshot.GetValue("vesselSpawning"));
            Assert.Equal("1323814.6578770601", snapshot.GetValue("lastUT"));
        }

        [Fact]
        public void NormalizeOrbitalSpawnMetadata_RewritesPartAtmosphereFields()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            part.AddValue("tempExt", "353.89914853869396");
            part.AddValue("tempExtUnexp", "4");
            part.AddValue("staticPressureAtm", "0.10801468253165093");

            VesselSnapshotOps.NormalizeOrbitalSpawnMetadata(snapshot, 200.0);

            Assert.Equal("0", part.GetValue("tempExt"));
            Assert.Equal("0", part.GetValue("tempExtUnexp"));
            Assert.Equal("0", part.GetValue("staticPressureAtm"));
        }

        [Fact]
        public void NormalizeOrbitalSpawnMetadata_CreatesMissingFields()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");

            VesselSnapshotOps.NormalizeOrbitalSpawnMetadata(snapshot, 123.5);

            Assert.Equal("-1", snapshot.GetValue("hgt"));
            Assert.Equal("0", snapshot.GetValue("distanceTraveled"));
            Assert.Equal("0", snapshot.GetValue("PQSMin"));
            Assert.Equal("0", snapshot.GetValue("PQSMax"));
            Assert.Equal("DEFAULT", snapshot.GetValue("altDispState"));
            Assert.Equal("False", snapshot.GetValue("skipGroundPositioning"));
            Assert.Equal("False", snapshot.GetValue("skipGroundPositioningForDroppedPart"));
            Assert.Equal("False", snapshot.GetValue("vesselSpawning"));
            Assert.Equal("123.5", snapshot.GetValue("lastUT"));
            Assert.Equal("0", part.GetValue("tempExt"));
            Assert.Equal("0", part.GetValue("tempExtUnexp"));
            Assert.Equal("0", part.GetValue("staticPressureAtm"));
        }

        #endregion

        #region OverrideSnapshotPosition (EVA spawn fix)

        [Fact]
        public void OverrideSnapshotPosition_UpdatesLatLonAlt()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");

            VesselSnapshotOps.OverrideSnapshotPosition(snapshot, 10.5, 20.5, 30.5, 0, "Test");

            Assert.Equal("10.5", snapshot.GetValue("lat"));
            Assert.Equal("20.5", snapshot.GetValue("lon"));
            Assert.Equal("30.5", snapshot.GetValue("alt"));
        }

        [Fact]
        public void OverrideSnapshotPosition_CreatesValuesWhenMissing()
        {
            var snapshot = new ConfigNode("VESSEL");

            VesselSnapshotOps.OverrideSnapshotPosition(snapshot, 10.5, 20.5, 30.5, 0, "Test");

            Assert.Equal("10.5", snapshot.GetValue("lat"));
            Assert.Equal("20.5", snapshot.GetValue("lon"));
            Assert.Equal("30.5", snapshot.GetValue("alt"));
        }

        [Fact]
        public void OverrideSnapshotPosition_NullSnapshot_NoThrow()
        {
            VesselSnapshotOps.OverrideSnapshotPosition(null, 10.5, 20.5, 30.5, 0, "Test");
            // No exception = pass
        }

        [Fact]
        public void OverrideSnapshotPosition_LogsOverride()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");

            VesselSnapshotOps.OverrideSnapshotPosition(snapshot, 10.5, 20.5, 30.5, 7, "Jeb");

            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") && l.Contains("Snapshot position override") && l.Contains("Jeb"));
        }

        [Fact]
        public void ResolveSpawnPosition_EvaVessel_UsesTrajectoryEndpoint()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                EvaCrewName = "Jebediah Kerman"
            };

            var lastPt = new TrajectoryPoint { latitude = 10.0, longitude = 20.0, altitude = 30.0 };
            VesselSpawner.ResolveSpawnPosition(rec, 0, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(10.0, lat);
            Assert.Equal(20.0, lon);
            Assert.Equal(30.0, alt);
        }

        [Fact]
        public void ResolveSpawnPosition_NonEvaVessel_UsesSnapshotPosition()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "1.0");
            snapshot.AddValue("lon", "2.0");
            snapshot.AddValue("alt", "3.0");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                EvaCrewName = null
            };

            var lastPt = new TrajectoryPoint { latitude = 10.0, longitude = 20.0, altitude = 30.0 };
            VesselSpawner.ResolveSpawnPosition(rec, 0, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(1.0, lat);
            Assert.Equal(2.0, lon);
            Assert.Equal(3.0, alt);
        }

        [Fact]
        public void ResolveSpawnPosition_BreakupContinuousSplashed_ClampsAltitudeToZero()
        {
            // Breakup-continuous recording with terminal=Splashed: last trajectory point
            // is still above sea level. Altitude must be clamped to 0. (#224)
            var rec = new Recording
            {
                VesselSnapshot = new ConfigNode("VESSEL"),
                EvaCrewName = null,
                ChildBranchPointId = "bp-crash",
                TerminalStateValue = TerminalState.Splashed
            };

            var lastPt = new TrajectoryPoint { latitude = -0.12, longitude = -73.72, altitude = 42.5 };
            VesselSpawner.ResolveSpawnPosition(rec, 13, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(-0.12, lat);
            Assert.Equal(-73.72, lon);
            Assert.Equal(0.0, alt);
            Assert.Contains(logLines, l => l.Contains("Clamped altitude") && l.Contains("SPLASHED"));
        }

        [Fact]
        public void ResolveSpawnPosition_BreakupContinuousSplashed_NegativeAlt_KeepsRecordedDepth()
        {
            // Owner ruling 2026-11-17 (reverses #313's sea-level floor): a Splashed end
            // spawns at its recorded depth, breakup-continuous endpoints included. With no
            // body resolved (headless) there is no sea floor to raise it to.
            var rec = new Recording
            {
                VesselSnapshot = new ConfigNode("VESSEL"),
                EvaCrewName = null,
                ChildBranchPointId = "bp-crash",
                TerminalStateValue = TerminalState.Splashed
            };

            var lastPt = new TrajectoryPoint { latitude = -0.12, longitude = -73.72, altitude = -1.5 };
            VesselSpawner.ResolveSpawnPosition(rec, 13, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(-1.5, alt);
            Assert.DoesNotContain(logLines, l => l.Contains("Clamped altitude") && l.Contains("SPLASHED"));
            Assert.Contains(logLines, l => l.Contains("Splashed spawn #13")
                && l.Contains("keeps its recorded depth alt=-1.5 (seaFloor=unknown, site=endpoint)"));
        }

        [Fact]
        public void ResolveSpawnPosition_NonBreakupSplashed_ClampsAltitudeToZero()
        {
            // Non-breakup recording that uses snapshot position: snapshot alt > 0 with
            // terminal=Splashed should still be clamped (safety net for all paths).
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "-0.12");
            snapshot.AddValue("lon", "-73.72");
            snapshot.AddValue("alt", "15.3");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                EvaCrewName = null,
                ChildBranchPointId = null,
                TerminalStateValue = TerminalState.Splashed
            };

            var lastPt = new TrajectoryPoint { latitude = 0, longitude = 0, altitude = 0 };
            VesselSpawner.ResolveSpawnPosition(rec, 5, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(-0.12, lat);
            Assert.Equal(-73.72, lon);
            Assert.Equal(0.0, alt);
        }

        [Fact]
        public void ResolveSpawnPosition_NonBreakupSplashed_NegativeSnapshotAltitude_KeepsRecordedDepth()
        {
            // Owner ruling 2026-11-17: a snapshot-based Splashed spawn below the waterline
            // keeps its depth (a submerged hull spawns submerged, where its ghost was).
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("lat", "-0.12");
            snapshot.AddValue("lon", "-73.72");
            snapshot.AddValue("alt", "-0.25");

            var rec = new Recording
            {
                VesselSnapshot = snapshot,
                EvaCrewName = null,
                ChildBranchPointId = null,
                TerminalStateValue = TerminalState.Splashed,
                VesselName = "Snapshot Floater"
            };

            var lastPt = new TrajectoryPoint { latitude = 0, longitude = 0, altitude = 0 };
            VesselSpawner.ResolveSpawnPosition(rec, 6, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(-0.12, lat);
            Assert.Equal(-73.72, lon);
            Assert.Equal(-0.25, alt);
            Assert.Contains(logLines, l =>
                l.Contains("Splashed spawn #6 (Snapshot Floater) keeps its recorded depth"));
        }

        [Fact]
        public void ResolveSpawnPosition_EvaLanded_FallsThroughToSplashedClamp()
        {
            // EVA recordings previously returned early, bypassing altitude clamping.
            // With terminal=Splashed and alt > 0, the EVA should now be clamped to 0. (#231)
            var rec = new Recording
            {
                VesselSnapshot = new ConfigNode("VESSEL"),
                EvaCrewName = "Jebediah Kerman",
                TerminalStateValue = TerminalState.Splashed
            };

            var lastPt = new TrajectoryPoint { latitude = 5.0, longitude = 10.0, altitude = 150.0, bodyName = "Kerbin" };
            VesselSpawner.ResolveSpawnPosition(rec, 7, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(5.0, lat);
            Assert.Equal(10.0, lon);
            Assert.Equal(0.0, alt);
            Assert.Contains(logLines, l => l.Contains("Clamped altitude") && l.Contains("SPLASHED"));
        }

        [Fact]
        public void ResolveSpawnPosition_EvaSplashed_NegativeEndpointAltitude_KeepsRecordedDepth()
        {
            // Bug #313 floored a splashed EVA kerbal recorded at -0.2 m to the water surface.
            // Owner ruling 2026-11-17 reverses that: he spawns where he was recorded (and where
            // his ghost was), and swims up from there.
            var rec = new Recording
            {
                VesselSnapshot = new ConfigNode("VESSEL"),
                EvaCrewName = "Raydred Kerman",
                TerminalStateValue = TerminalState.Splashed,
                VesselName = "Raydred Kerman"
            };

            var lastPt = new TrajectoryPoint
            {
                latitude = 1.25,
                longitude = -74.5,
                altitude = -0.213434,
                bodyName = "Kerbin"
            };

            VesselSpawner.ResolveSpawnPosition(rec, 25, lastPt, out double lat, out double lon, out double alt);

            Assert.Equal(1.25, lat);
            Assert.Equal(-74.5, lon);
            Assert.Equal(-0.213434, alt);
            Assert.Contains(logLines, l =>
                l.Contains("Splashed spawn #25 (Raydred Kerman) keeps its recorded depth alt=-0.2"));
        }

        // ── ClampAltitudeForLanded (pure, testable without CelestialBody) ──
        //
        // NEW SEMANTICS (#309 mesh-object positioning fix):
        //   The recorded altitude is trusted — it's where the vessel came to rest
        //   per the LANDED terminal state. We no longer down-clamp to PQS terrain,
        //   because body.TerrainAltitude() is blind to mesh objects (Island
        //   Airfield, launchpad, KSC buildings) and the old clamp buried any
        //   vessel recorded on a raised surface 19m below the runway. The only
        //   case where the clamp fires is when the recorded altitude is below
        //   (PQS terrain + UndergroundSafetyFloorMeters), meaning PQS terrain
        //   has shifted UP since recording (rare: KSP update / terrain mod).

        [Fact]
        public void ClampAltitudeForLanded_HighAboveTerrain_Preserved_Airfield()
        {
            // Butterfly Rover on the Island Airfield: recorded alt=133.9m, PQS
            // terrain beneath the airfield mesh=114.9m, mesh offset ~19m. The
            // old down-clamp buried the rover 17m underground. New behavior:
            // preserve the recorded altitude; KSP CheckGroundCollision will
            // settle against real colliders (airfield runway) after spawn.
            double result = VesselSpawner.ClampAltitudeForLanded(133.9, 114.9, 2, "Butterfly Rover");
            Assert.Equal(133.9, result);
            Assert.DoesNotContain(logLines, l => l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ClampAltitudeForLanded_BelowTerrain_PushedUp()
        {
            // Vessel at -5m, PQS terrain at 67m → below safety floor, push up.
            // This is the only case where we clamp now.
            double expected = 67.0 + VesselSpawner.UndergroundSafetyFloorMeters;
            double result = VesselSpawner.ClampAltitudeForLanded(-5.0, 67.0, 3, "Kerbal X");
            Assert.Equal(expected, result);
            Assert.Contains(logLines, l =>
                l.Contains("Clamped altitude") && l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ClampAltitudeForLanded_LowClearanceAboveTerrain_PushedToSafetyFloor_Bug282()
        {
            // #282 scenario: vessel recorded 0.9m above PQS terrain (Mk1-3 pod root
            // with wheels/legs extending below). This is below the 2m underground
            // safety floor, so we push up to terrain+2m. The safety floor handles
            // the "bury the pod" case without the old aggressive blanket down-clamp
            // that was breaking mesh-object positioning (Island Airfield, launchpad).
            double expected = 175.6 + VesselSpawner.UndergroundSafetyFloorMeters;
            double result = VesselSpawner.ClampAltitudeForLanded(176.5, 175.6, 41, "Kerbal X");
            Assert.Equal(expected, result);
            Assert.Contains(logLines, l =>
                l.Contains("Clamped altitude") && l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ClampAltitudeForLanded_AtSafetyFloor_Preserved()
        {
            // alt == safetyFloor exactly — treat as preserved (boundary).
            double safetyFloor = 67.0 + VesselSpawner.UndergroundSafetyFloorMeters;
            double result = VesselSpawner.ClampAltitudeForLanded(safetyFloor, 67.0, 3, "Kerbal X");
            Assert.Equal(safetyFloor, result);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ClampAltitudeForLanded_JustBelowSafetyFloor_PushedUp()
        {
            // 1 cm below the safety floor → push up by 1 cm to the floor.
            double safetyFloor = 67.0 + VesselSpawner.UndergroundSafetyFloorMeters;
            double result = VesselSpawner.ClampAltitudeForLanded(safetyFloor - 0.01, 67.0, 3, "Kerbal X");
            Assert.Equal(safetyFloor, result);
            Assert.Contains(logLines, l =>
                l.Contains("Clamped altitude") && l.Contains("below-pqs-floor"));
        }

        // ── The recorded rest height (todo LANDED-SPAWN-HANGS-IN-THE-AIR) ──

        [Theory]
        // The owner's Duna parachute debris of 2026-12-26: hung 1.7 m up.
        [InlineData(673.19743, 672.92448, 0.27295, 673.19743)]
        // The owner's Eve lander: at rest under the smooth PQS height.
        [InlineData(44.04334, 44.73711, -0.69377, 44.04334)]
        // Centimetres of settling between the last sample and the snapshot are no reason to move it.
        [InlineData(100.27, 100.0, 0.30, 100.27)]
        // The ground rose 0.8 m since: it stands as high over the new ground.
        [InlineData(100.3, 100.8, 0.3, 101.1)]
        // The ground dropped: never lowered.
        [InlineData(100.3, 99.5, 0.3, 100.3)]
        // Recorded on a runway mesh 19 m over the PQS height: unchanged.
        [InlineData(133.9, 114.9, 19.0, 133.9)]
        // A tall ship whose ground rose past it: the old floor, never more than 2 m.
        [InlineData(105.0, 106.0, 5.0, 108.0)]
        // A clearance no ground gives, or none: the old floor.
        [InlineData(100.3, 100.0, -11.0, 102.0)]
        [InlineData(100.3, 100.0, double.NaN, 102.0)]
        public void ClampAltitudeForLanded_StandsAtItsRecordedHeight(
            double alt, double terrain, double clearance, double expected)
        {
            Assert.Equal(expected,
                VesselSpawner.ClampAltitudeForLanded(alt, terrain, 665, "Debris", clearance), 5);
        }

        private static Recording LandedWithSamples(ReferenceFrame frame, double clearance)
        {
            var at = new TrajectoryPoint
            {
                ut = 20, latitude = 1.468217, longitude = -60.9683, altitude = 673.197,
                bodyName = "Duna", recordedGroundClearance = clearance,
            };
            TrajectoryPoint offset = at;
            offset.latitude = 3.0; offset.longitude = -4.0; offset.altitude = 12.0;
            offset.recordedGroundClearance = 99.0;
            bool relative = frame == ReferenceFrame.Relative;
            return new Recording
            {
                Points = new List<TrajectoryPoint> { relative ? offset : at },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = frame,
                        frames = new List<TrajectoryPoint> { relative ? offset : at },
                        bodyFixedFrames = relative ? new List<TrajectoryPoint> { at } : null,
                    },
                },
            };
        }

        [Theory]
        [InlineData(ReferenceFrame.Absolute)]
        [InlineData(ReferenceFrame.Relative)]
        public void ResolveRecordedRestClearance_ReadsTheLastBodyFixedSampleAtTheSpot(ReferenceFrame frame)
        {
            Recording rec = LandedWithSamples(frame, 0.273);
            Assert.Equal(0.273, VesselSpawner.ResolveRecordedRestClearance(rec, 1.468217, -60.9683, 673.2), 6);

            // The ship moved after the sample, or the sample is from higher up.
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, 1.4692, -60.9683, 673.2)));
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, 1.468217, -60.9673, 673.2)));
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, 1.468217, -60.9683, 674.0)));
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, double.NaN, -60.9683, 673.2)));
        }

        // A dropped stage of lane KSS-1 (2026-12-26_1748): it left physics range 0.7 s after it
        // touched down, so no sample carries a clearance, and it was lifted by 1.4 m. The owner's
        // Kerbin 2 and Duna 5 debris have the same gap.
        [Fact]
        public void ResolveRecordedRestClearance_NoSampleAtTheSpot_ReadsTheRecordingsEnd()
        {
            const double lat = -0.0869510456698222, lon = -74.528141744227369, alt = 63.907537650782615;
            Recording rec = LandedWithSamples(ReferenceFrame.Absolute, double.NaN);
            rec.TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = lat, longitude = lon, altitude = alt };
            rec.TerrainHeightAtEnd = 63.32245324307587;
            double clearance = VesselSpawner.ResolveRecordedRestClearance(rec, lat, lon, alt);
            Assert.Equal(0.585, clearance, 3);
            Assert.Equal(alt, VesselSpawner.ClampAltitudeForLanded(alt, 63.32245, 9, "Kerbal X Debris", clearance), 5);
            // The ground rose 3 m since: it stands as high over the new ground.
            Assert.Equal(66.907, VesselSpawner.ClampAltitudeForLanded(alt, 66.32245, 9, "Kerbal X Debris", clearance), 2);

            // Another spot, no ground height stored, or one over the ship: the old floor.
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, lat + 0.001, lon, alt)));
            rec.TerrainHeightAtEnd = double.NaN;
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(rec, lat, lon, alt)));
            rec.TerrainHeightAtEnd = alt + 20;
            Assert.Equal(65.32245, VesselSpawner.ClampAltitudeForLanded(alt, 63.32245, 9, "Kerbal X Debris",
                VesselSpawner.ResolveRecordedRestClearance(rec, lat, lon, alt)), 5);

            // A ground sample at the spot is the first choice.
            rec = LandedWithSamples(ReferenceFrame.Absolute, 0.273);
            rec.TerminalPosition = new SurfacePosition { body = "Duna", latitude = 1.468217, longitude = -60.9683, altitude = 673.2 };
            rec.TerrainHeightAtEnd = 672.0;
            Assert.Equal(0.273, VesselSpawner.ResolveRecordedRestClearance(rec, 1.468217, -60.9683, 673.2), 6);
        }

        [Fact]
        public void ResolveRecordedRestClearance_NoSample_IsUnknown()
        {
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(null, 0, 0, 0)));
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(new Recording(), 0, 0, 0)));
            Assert.True(double.IsNaN(VesselSpawner.ResolveRecordedRestClearance(
                LandedWithSamples(ReferenceFrame.Absolute, double.NaN), 1.468217, -60.9683, 673.2)));
        }

        [Fact]
        public void UndergroundSafetyFloorMeters_IsPinned()
        {
            // Pin the constant so unintended drift is caught in review.
            Assert.Equal(2.0, VesselSpawner.UndergroundSafetyFloorMeters);
            Assert.Equal(4.0, VesselSpawner.LandedGhostClearanceMeters);
        }

        #endregion

        #region StripEvaLadderState

        [Fact]
        public void StripEvaLadderState_ClearsLadderState()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            var module = part.AddNode("MODULE");
            module.AddValue("name", "KerbalEVA");
            module.AddValue("state", "Ladder (Acquire)");
            module.AddValue("OnALadder", "True");

            VesselSnapshotOps.StripEvaLadderState(snapshot, 0, "Jeb");

            // The state value is removed entirely so KerbalEVA.StartEVA picks the
            // correct st_idle_gr / st_idle_fl / st_swim_idle name at runtime
            // (#264 follow-up — was hardcoding invalid "idle" string).
            Assert.False(module.HasValue("state"));
            Assert.Equal("False", module.GetValue("OnALadder"));
        }

        [Fact]
        public void StripEvaLadderState_IgnoresNonLadderState()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            var module = part.AddNode("MODULE");
            module.AddValue("name", "KerbalEVA");
            module.AddValue("state", "st_idle_gr");

            VesselSnapshotOps.StripEvaLadderState(snapshot, 0, "Jeb");

            // Non-ladder state must be left alone — strip only when "ladder" appears.
            Assert.Equal("st_idle_gr", module.GetValue("state"));
        }

        [Fact]
        public void StripEvaLadderState_HandlesKerbalEVAFlight()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            var module = part.AddNode("MODULE");
            module.AddValue("name", "KerbalEVAFlight");
            module.AddValue("state", "Ladder_Idle");

            VesselSnapshotOps.StripEvaLadderState(snapshot, 0, "Jeb");

            Assert.False(module.HasValue("state"));
        }

        [Fact]
        public void StripEvaLadderState_NullSnapshot_NoThrow()
        {
            VesselSnapshotOps.StripEvaLadderState(null, 0, "Jeb");
        }

        [Fact]
        public void StripEvaLadderState_NoModules_NoThrow()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART");

            VesselSnapshotOps.StripEvaLadderState(snapshot, 0, "Jeb");
        }

        [Fact]
        public void StripEvaLadderState_LogsWhenStripped()
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            var module = part.AddNode("MODULE");
            module.AddValue("name", "KerbalEVA");
            module.AddValue("state", "Ladder (Acquire)");

            VesselSnapshotOps.StripEvaLadderState(snapshot, 3, "Val");

            Assert.Contains(logLines, l =>
                l.Contains("[Spawner]") && l.Contains("ladder state stripped") && l.Contains("Val"));
        }

        #endregion

        #region OverrideSituationFromTerminalState (#264 + #176 regression guard)

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingLanded_ReturnsLanded()
        {
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.Landed);
            Assert.Equal("LANDED", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingSplashed_ReturnsSplashed()
        {
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.Splashed);
            Assert.Equal("SPLASHED", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingOrbiting_ReturnsOrbiting()
        {
            // Regression guard for #176 — this path used to be an inline override in SpawnAtPosition.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.Orbiting);
            Assert.Equal("ORBITING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingDocked_ReturnsOrbiting()
        {
            // Regression guard for #176.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.Docked);
            Assert.Equal("ORBITING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingSubOrbital_ReturnsFlyingUnchanged()
        {
            // SubOrbital terminal doesn't map to an explicit override — we don't force LANDED
            // or ORBITING on a sub-orbital recording. The caller's decision logic decides.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.SubOrbital);
            Assert.Equal("FLYING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_LandedLandedInput_ReturnsUnchanged()
        {
            // Only fires on FLYING input. If DetermineSituation already returned LANDED,
            // we don't re-override.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("LANDED", TerminalState.Landed);
            Assert.Equal("LANDED", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_OrbitingHighSpeedLandedTerminal_ReturnsOrbitingUnchanged()
        {
            // A high-velocity classifier result is trusted over a potentially stale terminal state —
            // forcing LANDED on a fast-moving vessel would be dangerous. Only FLYING gets overridden.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("ORBITING", TerminalState.Landed);
            Assert.Equal("ORBITING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingNullTerminal_ReturnsFlyingUnchanged()
        {
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", null);
            Assert.Equal("FLYING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_FlyingDestroyed_ReturnsFlyingUnchanged()
        {
            // Destroyed has no stable resting situation — no override.
            string result = VesselSnapshotOps.OverrideSituationFromTerminalState("FLYING", TerminalState.Destroyed);
            Assert.Equal("FLYING", result);
        }

        [Fact]
        public void OverrideSituationFromTerminalState_WalkingKerbalRepro_ProducesLanded()
        {
            // Butterfly Rover repro in pure-function form (#264).
            // A kerbal walking on Kerbin's surface at 5m above terrain with 2 m/s speed has:
            //   alt = 5.0  (ClampAltitudeForLanded + clearance)
            //   overWater = false
            //   speed = 2.0
            //   orbitalSpeed ≈ 2296 (sqrt(GM/r) for Kerbin surface)
            // DetermineSituation returns "FLYING" (alt > 0, speed < 0.9 * orbitalSpeed).
            // Without OverrideSituationFromTerminalState, the kerbal spawns as FLYING and hits
            // the OrbitDriver.updateMode=UPDATE stale-orbit bug.
            string classified = VesselSnapshotOps.DetermineSituation(
                alt: 5.0, overWater: false, speed: 2.0, orbitalSpeed: 2296.0);
            Assert.Equal("FLYING", classified);

            string overridden = VesselSnapshotOps.OverrideSituationFromTerminalState(classified, TerminalState.Landed);
            Assert.Equal("LANDED", overridden);
        }

        private static bool InvokeTryResolveBodyIndex(CelestialBody body, out int index)
        {
            index = -1;
            MethodInfo method = typeof(LiveVesselSnapshot).GetMethod(
                "TryResolveBodyIndex",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);

            object[] args = { body, -1 };
            bool resolved = (bool)method.Invoke(null, args);
            if (resolved)
                index = (int)args[1];
            return resolved;
        }

        #endregion
    }
}
