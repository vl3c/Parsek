using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class VesselSwitchTreeTests : System.IDisposable
    {
        public VesselSwitchTreeTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            SetParsekFlightInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>
        /// Helper: creates a minimal RecordingTree with the given background vessel PIDs.
        /// </summary>
        private RecordingTree MakeTree(string activeRecId, params (uint pid, string recId)[] backgroundVessels)
        {
            var tree = new RecordingTree
            {
                Id = "tree_test",
                TreeName = "Test Tree",
                RootRecordingId = "rec_root",
                ActiveRecordingId = activeRecId
            };

            // Add active recording
            if (activeRecId != null)
            {
                tree.Recordings[activeRecId] = new Recording
                {
                    RecordingId = activeRecId,
                    VesselName = "Active Vessel",
                    ExplicitStartUT = 100.0,
                    ExplicitEndUT = 200.0
                };
            }

            // Add background recordings and populate BackgroundMap
            for (int i = 0; i < backgroundVessels.Length; i++)
            {
                var (pid, recId) = backgroundVessels[i];
                if (!tree.Recordings.ContainsKey(recId))
                {
                    tree.Recordings[recId] = new Recording
                    {
                        RecordingId = recId,
                        VesselName = $"Background Vessel {i}",
                        VesselPersistentId = pid,
                        ExplicitStartUT = 100.0,
                        ExplicitEndUT = 200.0
                    };
                }
                tree.BackgroundMap[pid] = recId;
            }

            return tree;
        }

        private static void AddTreeToCommittedStore(RecordingTree tree)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
        }

        private static void SetParsekFlightInstanceForTesting(ParsekFlight flight)
        {
            FieldInfo field = typeof(ParsekFlight).GetField(
                "<Instance>k__BackingField",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(null, flight);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(target, value);
        }

        private static GameStateEvent MakeEvent(
            GameStateEventType type,
            string key,
            double ut,
            string recordingId = "")
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = type,
                key = key,
                detail = "",
                recordingId = recordingId ?? ""
            };
        }

        #region DecideOnVesselSwitch with tree parameter

        [Fact]
        public void DecideOnVesselSwitch_NoTree_FallbackTransitionToBackground()
        {
            // No tree active, different PIDs -> TransitionToBackground (fallback)
            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, false, false, activeTree: null);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.TransitionToBackground, result);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_TargetInBackgroundMap_ReturnsPromote()
        {
            var tree = MakeTree("rec_active", (200, "rec_bg"));

            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, false, false, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.PromoteFromBackground, result);
        }

        [Fact]
        public void IdleSwitchToTrackedBackgroundMember_ArmsWatcherInsteadOfPromotingImmediately()
        {
            var tree = MakeTree("rec_active", (200, "rec_bg"));

            var treeDecision = FlightRecorder.DecideOnVesselSwitch(
                100,
                200,
                currentIsEva: false,
                recordingStartedAsEva: false,
                activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.PromoteFromBackground, treeDecision);

            bool shouldArm = ParsekFlightPostSwitchAutoRecord.ShouldArmPostSwitchAutoRecord(
                autoRecordOnFirstModificationAfterSwitchEnabled: true,
                isRecording: false,
                hasNewVessel: true,
                newVesselIsGhost: false);
            var armDecision = ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchAutoRecordArmDecision(
                shouldArm,
                trackedInActiveTree: tree.BackgroundMap.ContainsKey(200),
                newVesselIsFreshEva: false);

            Assert.Equal(
                ParsekFlight.PostSwitchAutoRecordArmDecision.ArmTrackedBackgroundMember,
                armDecision);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_TargetNotInTree_ReturnsTransition()
        {
            var tree = MakeTree("rec_active", (300, "rec_bg"));

            // PID 200 is not in the background map
            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, false, false, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.TransitionToBackground, result);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_EvaToEva_TakesPriority()
        {
            var tree = MakeTree("rec_active", (200, "rec_bg"));

            // EVA-to-EVA when started as EVA -> ContinueOnEva (tree does not override)
            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, currentIsEva: true, recordingStartedAsEva: true, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.ContinueOnEva, result);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_ChainToVessel_TakesPriority()
        {
            var tree = MakeTree("rec_active", (200, "rec_bg"));

            // Non-EVA when started as EVA -> ChainToVessel (tree does not override)
            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, currentIsEva: false, recordingStartedAsEva: true, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.ChainToVessel, result);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_SamePid_ReturnsNone()
        {
            var tree = MakeTree("rec_active");

            var result = FlightRecorder.DecideOnVesselSwitch(100, 100, false, false, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.None, result);
        }

        [Fact]
        public void DecideOnVesselSwitch_TreeActive_EmptyBackgroundMap_ReturnsTransition()
        {
            // Tree is active but background map is empty
            var tree = MakeTree("rec_active");

            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, false, false, activeTree: tree);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.TransitionToBackground, result);
        }

        #endregion

        #region BackgroundMap consistency

        [Fact]
        public void BackgroundMap_RebuiltCorrectly_AfterTransition()
        {
            var tree = new RecordingTree
            {
                Id = "tree_map",
                TreeName = "Map Test",
                RootRecordingId = "R1",
                ActiveRecordingId = "R1"
            };

            // R1 is active -> not in background
            tree.Recordings["R1"] = new Recording
            {
                RecordingId = "R1",
                VesselPersistentId = 100,
                TerminalStateValue = null
            };
            // R2 is background (not active, not terminated)
            tree.Recordings["R2"] = new Recording
            {
                RecordingId = "R2",
                VesselPersistentId = 200,
                TerminalStateValue = null
            };
            // R3 is terminated -> not in background
            tree.Recordings["R3"] = new Recording
            {
                RecordingId = "R3",
                VesselPersistentId = 300,
                TerminalStateValue = TerminalState.Destroyed
            };

            tree.RebuildBackgroundMap();

            // Only R2 should be in the background map
            Assert.Single(tree.BackgroundMap);
            Assert.True(tree.BackgroundMap.ContainsKey(200));
            Assert.Equal("R2", tree.BackgroundMap[200]);

            // Simulate transition: R1 goes to background, R2 becomes active
            tree.ActiveRecordingId = "R2";
            tree.RebuildBackgroundMap();

            // Now R1 should be in background, R2 should not (it's active)
            Assert.Single(tree.BackgroundMap);
            Assert.True(tree.BackgroundMap.ContainsKey(100));
            Assert.Equal("R1", tree.BackgroundMap[100]);
            Assert.False(tree.BackgroundMap.ContainsKey(200));
        }

        #endregion

        #region Committed spawned-vessel restore

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_PrefersLatestRestorableRecordingForSpawnedPid()
        {
            var tree = MakeTree("rec_other");
            tree.Recordings["rec_old"] = new Recording
            {
                RecordingId = "rec_old",
                VesselName = "Old Chain Segment",
                VesselPersistentId = 20,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                ChainId = "chain",
                ChainIndex = 0,
                TreeOrder = 0,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 150.0
            };
            tree.Recordings["rec_tip"] = new Recording
            {
                RecordingId = "rec_tip",
                VesselName = "Current Chain Tip",
                VesselPersistentId = 30,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                ChainId = "chain",
                ChainIndex = 1,
                TreeOrder = 1,
                ExplicitStartUT = 151.0,
                ExplicitEndUT = 200.0
            };

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 200,
                out RecordingTree matchedTree,
                out string matchedRecordingId);

            Assert.True(found);
            Assert.Same(tree, matchedTree);
            Assert.Equal("rec_tip", matchedRecordingId);
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_PrefersNewestCommittedTreeAcrossList()
        {
            var olderTree = MakeTree("old_active");
            olderTree.Id = "tree_old";
            olderTree.Recordings["old_tip"] = new Recording
            {
                RecordingId = "old_tip",
                VesselName = "Older Tip",
                VesselPersistentId = 10,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 150.0,
                TreeOrder = 0
            };

            var newerTree = MakeTree("new_active");
            newerTree.Id = "tree_new";
            newerTree.Recordings["new_tip"] = new Recording
            {
                RecordingId = "new_tip",
                VesselName = "Newer Tip",
                VesselPersistentId = 20,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                ExplicitStartUT = 151.0,
                ExplicitEndUT = 200.0,
                TreeOrder = 0
            };

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { olderTree, newerTree },
                activeVesselPid: 200,
                out RecordingTree matchedTree,
                out string matchedRecordingId);

            Assert.True(found);
            Assert.Same(newerTree, matchedTree);
            Assert.Equal("new_tip", matchedRecordingId);
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_AdoptedSourcePidMatchesSourceVessel()
        {
            var tree = MakeTree("rec_active");
            tree.Recordings["rec_active"].VesselPersistentId = 12345;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 12345;

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 12345,
                out RecordingTree matchedTree,
                out string matchedRecordingId);

            Assert.True(found);
            Assert.Same(tree, matchedTree);
            Assert.Equal("rec_active", matchedRecordingId);
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_MatchesTreeReloadedFromConfigNode()
        {
            // Regression for the v0.8.3 playtest bug: after Save → Load, the
            // scene-enter restore lookup used to miss because VesselSpawned was
            // not re-derived from the persisted spawnedPid. The full pipeline
            // covered here (tree save → ConfigNode → tree load → lookup) is the
            // realistic path that fires on every KSC → FLIGHT scene change.
            var tree = new RecordingTree
            {
                Id = "tree_reload",
                TreeName = "Reload Test",
                RootRecordingId = "rec_reload",
                ActiveRecordingId = "rec_reload"
            };
            tree.Recordings["rec_reload"] = new Recording
            {
                RecordingId = "rec_reload",
                VesselName = "Crater Crawler",
                VesselPersistentId = 4206290288u,
                SpawnedVesselPersistentId = 4206290288u,
                VesselSpawned = true,
                ExplicitStartUT = 10.0,
                ExplicitEndUT = 25.9,
                TreeId = "tree_reload"
            };

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            var reloaded = RecordingTree.Load(node);

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { reloaded },
                activeVesselPid: 4206290288u,
                out RecordingTree matchedTree,
                out string matchedRecordingId);

            Assert.True(found,
                "After Save → Load the restore-lookup must still match the spawned pid; " +
                "if this fails, the VesselSpawned invariant is not being rebuilt on load.");
            Assert.Same(reloaded, matchedTree);
            Assert.Equal("rec_reload", matchedRecordingId);
        }

        [Fact]
        public void PrepareCommittedTreeRestoreForSpawnedVessel_BackgroundTarget_UsesSpawnedPidAndClearsStaleBackgroundEntry()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Recordings["rec_active"].VesselPersistentId = 100;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 100;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;

            var action = ParsekFlight.PrepareCommittedTreeRestoreForSpawnedVessel(
                tree,
                targetRecordingId: "rec_tip",
                activeVesselPid: 200);

            Assert.Equal(
                ParsekFlight.CommittedSpawnedVesselRestoreAction.PromoteFromBackground,
                action);
            Assert.Null(tree.ActiveRecordingId);
            Assert.Equal("rec_active", tree.BackgroundMap[100]);
            Assert.False(tree.BackgroundMap.ContainsKey(20));
            Assert.DoesNotContain("rec_tip", tree.BackgroundMap.Values);
        }

        [Fact]
        public void PrepareCommittedTreeRestoreForSpawnedVessel_ActiveTarget_ResumesAndClearsStaleBackgroundEntry()
        {
            var tree = MakeTree("rec_active", (300, "rec_bg"));
            tree.Recordings["rec_active"].VesselPersistentId = 100;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 200;
            tree.BackgroundMap[50] = "rec_active";

            var action = ParsekFlight.PrepareCommittedTreeRestoreForSpawnedVessel(
                tree,
                targetRecordingId: "rec_active",
                activeVesselPid: 200);

            Assert.Equal(
                ParsekFlight.CommittedSpawnedVesselRestoreAction.ResumeActiveRecording,
                action);
            Assert.Equal("rec_active", tree.ActiveRecordingId);
            Assert.Single(tree.BackgroundMap);
            Assert.Equal("rec_bg", tree.BackgroundMap[300]);
            Assert.DoesNotContain("rec_active", tree.BackgroundMap.Values);
        }

        [Fact]
        public void TryTakeCommittedTreeForSpawnedVesselRestore_ClonesTreeAndAllowsRecommit()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Id = "tree_restore";
            tree.RootRecordingId = "rec_active";

            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 100;

            tree.Recordings["rec_tip"].TreeId = tree.Id;
            tree.Recordings["rec_tip"].VesselPersistentId = 20;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;
            tree.Recordings["rec_tip"].CreatingSessionId = "sess_restore";
            tree.Recordings["rec_tip"].SupersedeTargetId = "rec_old_tip";
            tree.Recordings["rec_tip"].ProvisionalForRpId = "rp_restore";
            tree.Recordings["rec_tip"].AutoAssignedStandaloneGroupName = "Kerbal X";

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 200,
                out RecordingTree liveTree,
                out string matchedRecordingId,
                out ParsekFlight.CommittedSpawnedVesselRestoreAction action);

            Assert.True(taken);
            Assert.NotSame(tree, liveTree);
            Assert.Equal("rec_tip", matchedRecordingId);
            Assert.Equal(
                ParsekFlight.CommittedSpawnedVesselRestoreAction.PromoteFromBackground,
                action);
            Assert.True(CommittedTreeRestoreAttempt.HasCommittedTreeRestoreAttemptForTesting);
            Assert.True(RecordingStore.IsCommittedRecordingId("rec_tip"));
            Assert.True(CommittedTreeRestoreAttempt.IsCommittedTreeRestoreAttemptRecordingId("rec_tip"));
            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Same(tree, RecordingStore.CommittedTrees[0]);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            Recording liveTip = liveTree.Recordings["rec_tip"];
            Assert.Equal("sess_restore", liveTip.CreatingSessionId);
            Assert.Equal("rec_old_tip", liveTip.SupersedeTargetId);
            Assert.Equal("rp_restore", liveTip.ProvisionalForRpId);
            Assert.Equal("Kerbal X", liveTip.AutoAssignedStandaloneGroupName);
            Assert.Equal(200u, liveTip.VesselPersistentId);
            Assert.False(liveTip.VesselSpawned);
            Assert.Equal(0u, liveTip.SpawnedVesselPersistentId);

            Recording committedTip = tree.Recordings["rec_tip"];
            Assert.Equal(20u, committedTip.VesselPersistentId);
            Assert.True(committedTip.VesselSpawned);
            Assert.Equal(200u, committedTip.SpawnedVesselPersistentId);

            TreeCommitService.CommitTree(liveTree);

            Assert.False(CommittedTreeRestoreAttempt.HasCommittedTreeRestoreAttemptForTesting);
            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Same(liveTree, RecordingStore.CommittedTrees[0]);
            Assert.Equal(liveTree.Recordings.Count, RecordingStore.CommittedRecordings.Count);
        }

        // catches (RESTORE-ATTEMPT-CUTOFF-AHEAD-OF-CLOCK): the restore take not handing the
        // resumed recording id and the live clock to the arm. The resumed tip's end (429.43) is a
        // prediction ahead of the clock, so its cutoff must be just below the live UT; the
        // sibling keeps its end.
        [Fact]
        public void TryTakeCommittedTreeForSpawnedVesselRestore_ResumedTipEndAheadOfClock_CutoffIsTheLiveUT()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Id = "tree_restore_ahead";
            tree.RootRecordingId = "rec_active";

            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 100;

            tree.Recordings["rec_tip"].TreeId = tree.Id;
            tree.Recordings["rec_tip"].VesselPersistentId = 20;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;
            tree.Recordings["rec_tip"].ExplicitEndUT = 429.43;

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 200,
                out RecordingTree liveTree,
                out string matchedRecordingId,
                out ParsekFlight.CommittedSpawnedVesselRestoreAction action,
                liveUT: 131.9);

            Assert.True(taken);
            Assert.Equal("rec_tip", matchedRecordingId);
            Assert.True(CommittedTreeRestoreAttempt.TryGetEventCutoff("rec_tip", out double tipCutoff));
            Assert.Equal(CommittedTreeRestoreAttempt.LargestDoubleBelow(131.9), tipCutoff);
            Assert.True(CommittedTreeRestoreAttempt.TryGetEventCutoff("rec_active", out double siblingCutoff));
            Assert.Equal(200.0, siblingCutoff);
            Assert.Equal("rec_tip", RecordingStore.CommittedTreeRestoreAttemptResumedRecordingId);
            Assert.Equal(131.9, RecordingStore.CommittedTreeRestoreAttemptResumeUT);
        }

        // The RF-11 shape: a merged Re-Fly provisional is the tree's ACTIVE recording, ended in a
        // predicted crash (terminal Destroyed, no recorded points, end 429.43) while its vessel
        // still flies. The restorable gate admits a Destroyed terminal only on the tree's active
        // recording, which is how the game resumed it; the take must arm its cutoff at the clock.
        [Fact]
        public void TryTakeCommittedTreeForSpawnedVesselRestore_DestroyedActiveProvisional_CutoffIsTheLiveUT()
        {
            var tree = new RecordingTree
            {
                Id = "tree_refly_provisional",
                TreeName = "Kerbal X",
                RootRecordingId = "rec_root",
                ActiveRecordingId = "rec_prov",
            };
            var root = new Recording
            {
                RecordingId = "rec_root", TreeId = tree.Id, VesselName = "Kerbal X",
                VesselPersistentId = 900, ExplicitStartUT = 100.0, ExplicitEndUT = 131.54,
                TerminalStateValue = TerminalState.Destroyed,
            };
            var prov = new Recording
            {
                RecordingId = "rec_prov", TreeId = tree.Id, VesselName = "Kerbal X",
                VesselPersistentId = 300, ExplicitStartUT = 131.54, ExplicitEndUT = 429.43,
                TerminalStateValue = TerminalState.Destroyed,
                ProvisionalForRpId = "rp_1", CreatingSessionId = "sess_1",
            };
            var booster = new Recording
            {
                RecordingId = "rec_booster", TreeId = tree.Id, VesselName = "Booster",
                VesselPersistentId = 301, ExplicitStartUT = 131.54, ExplicitEndUT = 500.0,
            };
            booster.Points.Add(new TrajectoryPoint { ut = 131.54, bodyName = "Kerbin" });
            booster.Points.Add(new TrajectoryPoint { ut = 500.0, bodyName = "Kerbin" });
            tree.Recordings[root.RecordingId] = root;
            tree.Recordings[prov.RecordingId] = prov;
            tree.Recordings[booster.RecordingId] = booster;
            AddTreeToCommittedStore(tree);
            Assert.Empty(prov.Points);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 300,
                out RecordingTree liveTree,
                out string matchedRecordingId,
                out ParsekFlight.CommittedSpawnedVesselRestoreAction action,
                liveUT: 131.9);

            Assert.True(taken);
            Assert.Equal("rec_prov", matchedRecordingId);
            Assert.Equal(ParsekFlight.CommittedSpawnedVesselRestoreAction.ResumeActiveRecording, action);
            Assert.True(CommittedTreeRestoreAttempt.TryGetEventCutoff("rec_prov", out double provCutoff));
            Assert.Equal(CommittedTreeRestoreAttempt.LargestDoubleBelow(131.9), provCutoff);
            Assert.True(CommittedTreeRestoreAttempt.TryGetEventCutoff("rec_booster", out double boosterCutoff));
            Assert.Equal(500.0, boosterCutoff);
            Assert.True(CommittedTreeRestoreAttempt.TryGetEventCutoff("rec_root", out double rootCutoff));
            Assert.Equal(131.54, rootCutoff);
        }

        [Fact]
        public void DiscardPendingTree_AfterCommittedSpawnedRestore_KeepsCommittedTreeAndPurgesAttemptEventTails()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Id = "tree_restore_discard";
            tree.RootRecordingId = "rec_active";

            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 100;

            tree.Recordings["rec_tip"].TreeId = tree.Id;
            tree.Recordings["rec_tip"].VesselPersistentId = 20;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 200,
                out RecordingTree liveTree,
                out string matchedRecordingId,
                out ParsekFlight.CommittedSpawnedVesselRestoreAction action);

            Assert.True(taken);
            Assert.NotSame(tree, liveTree);
            Assert.Equal("rec_tip", matchedRecordingId);
            Assert.Equal(
                ParsekFlight.CommittedSpawnedVesselRestoreAction.PromoteFromBackground,
                action);
            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Same(tree, RecordingStore.CommittedTrees[0]);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            Assert.True(CommittedTreeRestoreAttempt.HasCommittedTreeRestoreAttemptForTesting);

            var historicalEvent = MakeEvent(
                GameStateEventType.TechResearched,
                "history-before-restore",
                150.0,
                "rec_tip");
            var attemptEvent = MakeEvent(
                GameStateEventType.TechResearched,
                "attempt-after-restore",
                250.0,
                "rec_tip");
            GameStateStore.AddEvent(ref historicalEvent);
            GameStateStore.AddEvent(ref attemptEvent);
            Assert.False(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(historicalEvent));
            Assert.True(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(attemptEvent));
            Assert.True(ParsekScenario.ShouldDeferPendingEventMilestoneFlushForSave());

            liveTree.Recordings["rec_tip"].VesselPersistentId = 200;
            liveTree.Recordings["rec_tip"].VesselSpawned = false;
            liveTree.Recordings["rec_tip"].SpawnedVesselPersistentId = 0;
            liveTree.Recordings["rec_tip"].FilesDirty = true;
            PendingTreeSlot.StashPendingTree(liveTree);

            TreeDiscardService.DiscardPendingTree();

            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.False(CommittedTreeRestoreAttempt.HasCommittedTreeRestoreAttemptForTesting);
            Assert.False(ParsekScenario.ShouldDeferPendingEventMilestoneFlushForSave());
            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            RecordingTree restoredTree = RecordingStore.CommittedTrees[0];
            Assert.Same(tree, restoredTree);
            Assert.Equal("rec_active", restoredTree.ActiveRecordingId);
            Recording restoredTip = restoredTree.Recordings["rec_tip"];
            Assert.Equal(20u, restoredTip.VesselPersistentId);
            Assert.True(restoredTip.VesselSpawned);
            Assert.Equal(200u, restoredTip.SpawnedVesselPersistentId);
            Assert.Contains(
                GameStateStore.Events,
                e => e.key == "history-before-restore");
            Assert.DoesNotContain(
                GameStateStore.Events,
                e => e.key == "attempt-after-restore");
            Assert.Contains(RecordingStore.CommittedRecordings,
                rec => ReferenceEquals(rec, restoredTree.Recordings["rec_active"]));
            Assert.Contains(RecordingStore.CommittedRecordings,
                rec => ReferenceEquals(rec, restoredTip));
        }

        // Fails if: DiscardPendingTree purges the armed attempt's same-id event tails
        // (or clears the attempt) while discarding a DIFFERENT tree's pending copy.
        // Both steps are gated on the pending-match guard: purging for an attempt that
        // stays armed destroys state its suppression contract is still hiding from
        // every save, and clearing another tree's attempt would drop the guard the
        // clone teardowns rely on. The sibling cell above pins the matching case
        // (purge + clear DO happen); this one pins the non-matching case.
        [Fact]
        public void DiscardPendingTree_OtherPendingTree_KeepsArmedAttemptAndItsEventTails()
        {
            var attemptTree = MakeTree("rec_attempt");
            attemptTree.Id = "tree_attempt_other";
            attemptTree.RootRecordingId = "rec_attempt";
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(attemptTree, "test-arm");
            Assert.True(CommittedTreeRestoreAttempt.HasCommittedTreeRestoreAttemptForTesting);

            var attemptTail = MakeEvent(
                GameStateEventType.TechResearched,
                "attempt-tail",
                250.0,
                "rec_attempt");
            GameStateStore.AddEvent(ref attemptTail);
            Assert.True(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(
                    attemptTail));

            var pendingTree = MakeTree("rec_pending");
            pendingTree.Id = "tree_pending_not_the_attempt";
            PendingTreeSlot.StashPendingTree(pendingTree);

            TreeDiscardService.DiscardPendingTree();

            Assert.False(PendingTreeSlot.HasPendingTree);
            // The attempt belongs to ANOTHER tree: neither its suppressed tail nor its
            // arm may go with this discard.
            Assert.Contains(GameStateStore.Events, e => e.key == "attempt-tail");
            Assert.True(
                CommittedTreeRestoreAttempt.IsCommittedTreeRestoreAttemptTree("tree_attempt_other"));
        }

        [Fact]
        public void CommittedTreeRestoreAttemptEventPersistenceFilter_OnlySuppressesPostCommitTail()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Id = "tree_restore_filter";
            tree.RootRecordingId = "rec_active";

            tree.Recordings["rec_tip"].TreeId = tree.Id;
            tree.Recordings["rec_tip"].VesselPersistentId = 20;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;
            tree.Recordings["rec_tip"].ExplicitEndUT = 200.0;

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 200,
                out _,
                out _,
                out _);

            Assert.True(taken);

            var before = MakeEvent(
                GameStateEventType.TechResearched,
                "before",
                199.0,
                "rec_tip");
            var boundary = MakeEvent(
                GameStateEventType.TechResearched,
                "boundary",
                200.0,
                "rec_tip");
            var after = MakeEvent(
                GameStateEventType.TechResearched,
                "after",
                200.0001,
                "rec_tip");
            var otherRecording = MakeEvent(
                GameStateEventType.TechResearched,
                "other",
                250.0,
                "rec_other");

            Assert.False(CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(before));
            Assert.False(CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(boundary));
            Assert.True(CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(after));
            Assert.False(CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(otherRecording));
        }

        [Fact]
        public void CommittedTreeRestoreAttemptEventPersistenceFilter_SuppressesPendingOnlyAttemptIds()
        {
            var tree = MakeTree("rec_active", (20, "rec_tip"));
            tree.Id = "tree_restore_pending_ids";
            tree.RootRecordingId = "rec_active";

            tree.Recordings["rec_tip"].TreeId = tree.Id;
            tree.Recordings["rec_tip"].VesselPersistentId = 20;
            tree.Recordings["rec_tip"].VesselSpawned = true;
            tree.Recordings["rec_tip"].SpawnedVesselPersistentId = 200;
            tree.Recordings["rec_tip"].TerminalStateValue = TerminalState.Orbiting;
            tree.Recordings["rec_tip"].ExplicitEndUT = 200.0;

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 200,
                out RecordingTree liveTree,
                out _,
                out _);

            Assert.True(taken);

            liveTree.AddOrReplaceRecording(new Recording
            {
                RecordingId = "rec_attempt_child",
                TreeId = liveTree.Id,
                VesselName = "Attempt Child",
                ExplicitStartUT = 210.0,
                ExplicitEndUT = 240.0
            });

            var activeFlight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            SetPrivateField(activeFlight, "activeTree", liveTree);
            SetParsekFlightInstanceForTesting(activeFlight);

            var activePendingOnlyEvent = MakeEvent(
                GameStateEventType.TechResearched,
                "active-pending-only",
                220.0,
                "rec_attempt_child");
            Assert.True(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(activePendingOnlyEvent));

            SetParsekFlightInstanceForTesting(null);
            PendingTreeSlot.StashPendingTree(liveTree);

            var stashedPendingOnlyEvent = MakeEvent(
                GameStateEventType.TechResearched,
                "stashed-pending-only",
                225.0,
                "rec_attempt_child");
            Assert.True(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(stashedPendingOnlyEvent));

            var unrelatedPendingOnlyEvent = MakeEvent(
                GameStateEventType.TechResearched,
                "unrelated-pending-only",
                225.0,
                "rec_unrelated");
            Assert.False(
                CommittedTreeRestoreAttempt.ShouldSuppressCommittedTreeRestoreAttemptEventPersistence(unrelatedPendingOnlyEvent));
        }

        [Fact]
        public void CommitTree_SameTreeIdCopyWithPayloadChanges_ReplacesCommittedTree()
        {
            var tree = MakeTree("rec_active");
            tree.Id = "tree_payload_replace";
            tree.RootRecordingId = "rec_active";
            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].Points.Add(new TrajectoryPoint { ut = 100.0 });
            tree.Recordings["rec_active"].ExplicitEndUT = 100.0;

            AddTreeToCommittedStore(tree);

            RecordingTree liveTree = RecordingTree.DeepClone(tree);
            liveTree.Recordings["rec_active"].Points.Add(new TrajectoryPoint { ut = 250.0 });
            liveTree.Recordings["rec_active"].ExplicitEndUT = 250.0;

            TreeCommitService.CommitTree(liveTree);

            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Same(liveTree, RecordingStore.CommittedTrees[0]);
            Recording committed = RecordingStore.CommittedRecordings[0];
            Assert.Same(liveTree.Recordings["rec_active"], committed);
            Assert.Equal(2, committed.Points.Count);
            Assert.Equal(250.0, committed.EndUT);
        }

        [Fact]
        public void TryTakeCommittedTreeForSpawnedVesselRestore_ClearsPriorSpawnFlagsAndKeepsLivePid()
        {
            // Regression for v0.8.3 post-fix playtest: after the copy-on-write restore
            // lands a committed tree copy into the active slot, the target recording's
            // prior-commit VesselSpawned / SpawnedVesselPersistentId must be cleared.
            // Otherwise the merge dialog's CanPersistVessel → ShouldSpawnAtRecordingEnd
            // chain sees "already spawned (VesselSpawned=true)" and defaults the leaf
            // to ghost-only, which nulls the VesselSnapshot at commit time and breaks
            // subsequent KSC spawns with "no vessel snapshot".
            var tree = MakeTree("rec_resume");
            tree.Id = "tree_clear_flags";
            tree.RootRecordingId = "rec_resume";
            tree.ActiveRecordingId = "rec_resume";

            tree.Recordings["rec_resume"].TreeId = tree.Id;
            tree.Recordings["rec_resume"].VesselPersistentId = 11111;
            tree.Recordings["rec_resume"].VesselSpawned = true;
            tree.Recordings["rec_resume"].SpawnedVesselPersistentId = 12345;
            tree.Recordings["rec_resume"].TerminalStateValue = TerminalState.Landed;

            AddTreeToCommittedStore(tree);

            bool taken = ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                activeVesselPid: 12345,
                out RecordingTree liveTree,
                out string matchedRecordingId,
                out ParsekFlight.CommittedSpawnedVesselRestoreAction action);

            Assert.True(taken);
            Assert.Equal("rec_resume", matchedRecordingId);
            Assert.Equal(
                ParsekFlight.CommittedSpawnedVesselRestoreAction.ResumeActiveRecording,
                action);

            Recording resumed = liveTree.Recordings["rec_resume"];
            Assert.False(resumed.VesselSpawned,
                "VesselSpawned must reset on restore so CanPersistVessel returns true at re-commit.");
            Assert.Equal(0u, resumed.SpawnedVesselPersistentId);
            Assert.Equal(12345u, resumed.VesselPersistentId);
        }

        [Fact]
        public void IsCommittedSpawnedRecordingRestorable_RejectsTerminalStates()
        {
            TerminalState[] blockedStates =
            {
                TerminalState.Destroyed,
                TerminalState.Recovered,
                TerminalState.Docked,
                TerminalState.Boarded
            };

            for (int i = 0; i < blockedStates.Length; i++)
            {
                var tree = MakeTree("rec_other");
                var rec = new Recording
                {
                    RecordingId = "rec_tip",
                    VesselPersistentId = 20,
                    VesselSpawned = true,
                    SpawnedVesselPersistentId = 200,
                    TerminalStateValue = blockedStates[i]
                };

                tree.Recordings["rec_tip"] = rec;
                Assert.False(ParsekFlight.IsCommittedSpawnedRecordingRestorable(tree, rec));
            }
        }

        [Fact]
        public void IsCommittedSpawnedRecordingRestorable_RejectsMidChainSegment()
        {
            var tree = MakeTree("rec_other");
            var rec = new Recording
            {
                RecordingId = "rec_mid",
                VesselPersistentId = 20,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                ChainId = "chain",
                ChainIndex = 0,
                ChainBranch = 0
            };
            var next = new Recording
            {
                RecordingId = "rec_tip",
                VesselPersistentId = 21,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 201,
                ChainId = "chain",
                ChainIndex = 1,
                ChainBranch = 0
            };

            tree.Recordings[rec.RecordingId] = rec;
            tree.Recordings[next.RecordingId] = next;

            Assert.False(ParsekFlight.IsCommittedSpawnedRecordingRestorable(tree, rec));
        }

        #endregion

        #region Fresh-launch restore guard

        // Regression for the relaunch tree-collision bug: the previous mission's
        // committed recording carries a stale SpawnedVesselPersistentId that KSP's
        // deterministic craft-derived persistentId reuses on the next VAB launch.
        // The guard is two pieces:
        //   1. IsFreshLaunchStartupBehaviour gates the Start-time capture on
        //      FlightDriver.StartupBehaviour (KSP's scene-startup mode, stable
        //      for the entire scene — no missionTime expiry, no event race).
        //   2. ShouldSkipCommittedTreeRestoreForFreshLaunch is a pure pid match
        //      against the captured rollout vessel pid. The identity component
        //      is what keeps mid-scene switches to other already-spawned
        //      committed vessels working: their pid won't match the captured
        //      rollout pid, so their committed-tree restore proceeds.
        // See logs/2026-05-13_1850_kerbal-x-merge-bug; KSP.log line 53466 shows
        // the VAB craft loader ("Loading ship from file: ...Auto-Saved Ship.craft")
        // running through FlightDriver's NEW_FROM_FILE branch.

        [Fact]
        public void IsFreshLaunchStartupBehaviour_TrueForNewFromFile()
        {
            // VAB/SPH Launch button.
            Assert.True(ParsekFlight.IsFreshLaunchStartupBehaviour(
                FlightDriver.StartupBehaviours.NEW_FROM_FILE));
        }

        [Fact]
        public void IsFreshLaunchStartupBehaviour_TrueForNewFromCraftNode()
        {
            // Mission Builder / scenario inline-craft launch path.
            Assert.True(ParsekFlight.IsFreshLaunchStartupBehaviour(
                FlightDriver.StartupBehaviours.NEW_FROM_CRAFT_NODE));
        }

        [Fact]
        public void IsFreshLaunchStartupBehaviour_FalseForResumeSavedFile()
        {
            // Tracking station load, F9 quickload, or any .sfs-based resume.
            Assert.False(ParsekFlight.IsFreshLaunchStartupBehaviour(
                FlightDriver.StartupBehaviours.RESUME_SAVED_FILE));
        }

        [Fact]
        public void IsFreshLaunchStartupBehaviour_FalseForResumeSavedCache()
        {
            // Revert to launch or other GameBackup cache restore.
            Assert.False(ParsekFlight.IsFreshLaunchStartupBehaviour(
                FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE));
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_SkipsForCapturedRolloutPid()
        {
            // The fresh-launch vessel coming back through the dispatcher in a
            // NEW_FROM_FILE scene: pid matches the captured scene-entry pid → skip.
            Assert.True(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: 2708531065u,
                freshRolloutVesselPid: 2708531065u));
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_AllowsRestoreOfDifferentCommittedSpawnedPidInNewFromFileScene()
        {
            // Regression: scene loaded via NEW_FROM_FILE so the Start-time capture
            // ran and stored the fresh-launch craft's pid into freshRolloutVesselPid.
            // The player then switches to a legitimate Parsek-spawned vessel from
            // an older committed tree, whose pid is different. The guard must NOT
            // skip — restore needs to proceed so TryFindCommittedTreeForSpawnedVessel
            // can match the real spawned pid and the committed tree resumes.
            //
            // Without an identity component, an idle-in-this-scene player could
            // never resume a legitimate committed recording in a fresh-launch
            // scene (auto-record may not arm, missed-switch recovery keeps calling
            // the dispatcher, and a scene-wide guard would short-circuit forever).
            const uint freshLaunchPid = 2708531065u;       // newly rolled-out craft
            const uint olderCommittedSpawnedPid = 4206290288u; // an older committed-tree spawn
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: olderCommittedSpawnedPid,
                freshRolloutVesselPid: freshLaunchPid));
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_IdentityMatrix()
        {
            // Single self-contained truth table covering the four scenarios in a
            // NEW_FROM_FILE / NEW_FROM_CRAFT_NODE scene (freshRolloutVesselPid != 0)
            // and the save-load case (freshRolloutVesselPid == 0). The captured pid
            // alone — not StartupBehaviour — drives the skip decision, so legitimate
            // mid-scene switches keep resuming their committed trees.
            const uint X = 2708531065u;  // captured fresh-launch pid (NEW_FROM_FILE)
            const uint Y = 4206290288u;  // an older Parsek-spawned committed vessel
            const uint Z = 0u;           // no capture (RESUME_SAVED_FILE / CACHE)

            // Fresh launch craft, in a fresh-launch scene → skip (the documented bug case).
            Assert.True(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: X, freshRolloutVesselPid: X));

            // Player switches to a different committed vessel in the same scene → allow.
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: Y, freshRolloutVesselPid: X));

            // Player switches back to the fresh launch craft → the pid rule still skips; the
            // switch lifts it once the craft's own flight is saved (FindSavedFlightOfFreshRollout).
            Assert.True(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: X, freshRolloutVesselPid: X));

            // Save load / revert / tracking station scene → no capture → never skip.
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: X, freshRolloutVesselPid: Z));
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: Y, freshRolloutVesselPid: Z));
        }

        // catches: a craft launched in this scene, saved by a vessel switch and switched back to
        // that starts another mission at every return; and the guard lifted by an earlier launch
        // of the same craft file, which carries the same pid (todo MINER-ROUTE-NOT-OFFERED).
        [Theory]
        [InlineData(500u, "aaaa", "aaaa", true)]   // its own saved flight
        [InlineData(500u, "bbbb", "aaaa", false)]  // an earlier launch of the same craft
        [InlineData(500u, null, "aaaa", false)]    // the recording's launch is unknown
        [InlineData(500u, "aaaa", null, false)]    // the live ship's launch is unknown
        [InlineData(501u, "aaaa", "aaaa", false)]  // another ship
        public void FindSavedFlightOfFreshRollout_NeedsThePidAndBothLaunchGuids(
            uint recordedPid, string recordedGuid, string liveGuid, bool found)
        {
            var rec = new Recording
            {
                RecordingId = "saved",
                VesselPersistentId = recordedPid,
                RecordedVesselGuid = recordedGuid
            };
            var tree = new RecordingTree { Id = "t" };
            tree.Recordings[rec.RecordingId] = rec;
            var trees = new List<RecordingTree> { null, tree };

            Assert.Equal(found ? rec : null, ParsekFlight.FindSavedFlightOfFreshRollout(
                trees, newVesselPid: 500u, newVesselGuid: liveGuid, freshRolloutVesselPid: 500u));
        }

        [Fact]
        public void FindSavedFlightOfFreshRollout_NotTheRolloutOrNothingSaved_FindsNothing()
        {
            var rec = new Recording { RecordingId = "saved", VesselPersistentId = 500u, RecordedVesselGuid = "aaaa" };
            var tree = new RecordingTree { Id = "t" };
            tree.Recordings[rec.RecordingId] = rec;
            var trees = new List<RecordingTree> { tree };

            Assert.Null(ParsekFlight.FindSavedFlightOfFreshRollout(trees, 500u, "aaaa", freshRolloutVesselPid: 0u));
            Assert.Null(ParsekFlight.FindSavedFlightOfFreshRollout(trees, 500u, "aaaa", freshRolloutVesselPid: 7u));
            Assert.Null(ParsekFlight.FindSavedFlightOfFreshRollout(null, 500u, "aaaa", freshRolloutVesselPid: 500u));
        }

        // catches: the switch consumed (and the vessel's tree restore refused) before the guard
        // is lifted, or the restore no longer asking for the lifted guard.
        [Fact]
        public void FreshRolloutGuard_IsLiftedBeforeTheSwitchIntentIsConsumed()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(
                ParsekFlightSourceFiles.ReadAll(System.IO.Path.Combine(root, "Source", "Parsek")));
            int handler = src.IndexOf("NoteSwitchBackToFreshRollout(newVessel)", System.StringComparison.Ordinal);
            Assert.True(handler >= 0);
            int consume = src.IndexOf("SwitchContinuation.TryConsumeStockActionIntent(newVessel)", System.StringComparison.Ordinal);
            Assert.True(consume > handler);
            Assert.Contains("if (!freshRolloutFlightSaved", src);
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_AllowsWhenNoRolloutCaptured()
        {
            // RESUME_SAVED_FILE / RESUME_SAVED_CACHE scene: the capture step
            // skipped, freshRolloutVesselPid is 0, and the active vessel keeps
            // its committed recording restore path.
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: 2708531065u,
                freshRolloutVesselPid: 0u));
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_AllowsWhenActivePidZero()
        {
            // No active vessel yet — the existing activeVesselPid==0 short-circuit
            // in the dispatcher handles this uniformly, but the helper still
            // returns false defensively so a stray call without active vessel
            // doesn't suppress a future legitimate restore.
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: 0u,
                freshRolloutVesselPid: 2708531065u));
        }

        [Fact]
        public void ShouldSkipCommittedTreeRestoreForFreshLaunch_AllowsWhenBothZero()
        {
            Assert.False(ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch(
                activeVesselPid: 0u,
                freshRolloutVesselPid: 0u));
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_DirectVesselPidMatchForFreshLaunchedRecording()
        {
            // Regression for the kerbal-x-grouping-bug repro (post-#876
            // playtest 2026-05-17). A fresh-launched vessel (NEW_FROM_FILE)
            // commits its mission recording with VesselSpawned=false and
            // SpawnedVesselPersistentId=0, but VesselPersistentId equal to
            // the live PID still occupying the save. When the player Map-
            // Switch-To's that vessel, the committed-clone path must
            // recognise the recording via direct VesselPersistentId match;
            // otherwise the new switch-segment ends up in a fresh standalone
            // tree disjoint from the original mission tree (which then gets
            // its own auto-group and the segment appears outside the
            // mission's group in the UI).
            var tree = MakeTree("rec_orbiting");
            tree.Recordings["rec_orbiting"].VesselPersistentId = 2708531065u;
            tree.Recordings["rec_orbiting"].VesselSpawned = false;
            tree.Recordings["rec_orbiting"].SpawnedVesselPersistentId = 0u;
            tree.Recordings["rec_orbiting"].TerminalStateValue = TerminalState.Orbiting;

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 2708531065u,
                out RecordingTree matchedTree,
                out string matchedRecordingId);

            Assert.True(found,
                "A fresh-launched committed recording whose VesselPersistentId equals " +
                "the live PID must be matched by the committed-clone lookup so the " +
                "new switch-segment attaches to the existing mission tree.");
            Assert.Same(tree, matchedTree);
            Assert.Equal("rec_orbiting", matchedRecordingId);
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_DirectPidMatchGuidMismatch_DoesNotMatchRelaunch()
        {
            // #976-class: a relaunch of the same craft reuses the baked pid but carries a
            // different launch guid, so the direct-pid restore must NOT adopt the new flight
            // into the prior mission's tree (the RESUME/quickload hole the fresh-rollout guard misses).
            var tree = MakeTree("rec_orbiting");
            tree.Recordings["rec_orbiting"].VesselPersistentId = 2708531065u;
            tree.Recordings["rec_orbiting"].VesselSpawned = false;
            tree.Recordings["rec_orbiting"].SpawnedVesselPersistentId = 0u;
            tree.Recordings["rec_orbiting"].TerminalStateValue = TerminalState.Orbiting;
            tree.Recordings["rec_orbiting"].RecordedVesselGuid = "2b6e6a60d2c947489753371317fa067e";

            bool foundRelaunch = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 2708531065u,
                out RecordingTree _,
                out string _,
                activeVesselGuid: "a424011b746440baae6030e225c9de31"); // different launch
            Assert.False(foundRelaunch, "A relaunch (different launch guid) must not match the prior tree.");

            bool foundSameLaunch = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 2708531065u,
                out RecordingTree matchedTree,
                out string matchedRecordingId,
                activeVesselGuid: "2b6e6a60d2c947489753371317fa067e"); // same launch
            Assert.True(foundSameLaunch, "The same launch (matching guid) must still match.");
            Assert.Same(tree, matchedTree);
            Assert.Equal("rec_orbiting", matchedRecordingId);
        }

        [Fact]
        public void TryFindCommittedTreeForSpawnedVessel_DoesNotMatchNonActiveDestroyedFreshLaunchRecording()
        {
            // A direct-VesselPersistentId-match recording is still gated by
            // IsCommittedSpawnedRecordingRestorable. A destroyed non-active
            // recording must not be returned as a restore target (the
            // active-recording short-circuit in IsCommittedSpawnedRecording-
            // Restorable intentionally bypasses the terminal-state filter,
            // so the test uses a non-active dead leaf).
            var tree = MakeTree("rec_active");
            // The active recording is unrelated to the focused PID (different
            // vessel altogether) so we can exercise the dead-leaf path.
            tree.Recordings["rec_active"].VesselPersistentId = 9999u;

            tree.Recordings["rec_dead"] = new Recording
            {
                RecordingId = "rec_dead",
                VesselName = "Old Wreck",
                VesselPersistentId = 2708531065u,
                VesselSpawned = false,
                SpawnedVesselPersistentId = 0u,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitStartUT = 50.0,
                ExplicitEndUT = 90.0,
                TreeOrder = 1
            };

            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                new List<RecordingTree> { tree },
                activeVesselPid: 2708531065u,
                out RecordingTree _,
                out string _);

            Assert.False(found,
                "Direct-PID match must still respect the restorability gate; " +
                "non-active terminal-state recordings are not valid continuation parents.");
        }

        #endregion

        #region Existing tests still pass with default activeTree parameter

        [Fact]
        public void DecideOnVesselSwitch_LegacyCallsite_NoTreeParam_StillWorks()
        {
            // This verifies that existing callers using the old 5-parameter signature
            // still compile and produce correct results (activeTree defaults to null)
            var result = FlightRecorder.DecideOnVesselSwitch(100, 200, false, false);
            Assert.Equal(FlightRecorder.VesselSwitchDecision.TransitionToBackground, result);
        }

        #endregion

        // =================================================================
        // Bug 5 (post-#876 playtest 2026-05-17): TryRouteCommittedSpawnedClone
        // must recognize Parsek-spawned vessels (live PID stored on the
        // committed recording as SpawnedVesselPersistentId, not
        // VesselPersistentId). Before this fix, the lookup matched only
        // VesselPersistentId, so a Switch-To on a Parsek-spawned vessel fell
        // through to standalone routing.
        //
        // We can't drive TryRouteCommittedSpawnedClone end-to-end from xUnit
        // (Unity Vessel needed); the helper under test is
        // TryFindCommittedTreeMatchingVessel, which is the actual lookup
        // routing branches through.
        // =================================================================

        // Fails if: the lookup falls back to standalone for a focused PID
        // that came from Parsek's own spawn-at-end pipeline.
        [Fact]
        public void TryFindCommittedTreeMatchingVessel_FocusedPidIsParsekSpawnedFromCommittedTree_ReturnsTrue()
        {
            // Build a committed tree whose recording has the spawned-vessel
            // form: original VesselPersistentId is 100 (the PID at recording
            // time), and SpawnedVesselPersistentId=999 is the live PID Parsek
            // minted when it spawned the vessel at end-of-recording.
            var tree = MakeTree("rec_active");
            tree.Id = "tree_spawned";
            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100u;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 999u;
            tree.Recordings["rec_active"].TerminalStateValue = TerminalState.Orbiting;

            AddTreeToCommittedStore(tree);

            // Focused PID = the live spawned PID, not the recording PID.
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(999u));
            // Direct PID match path still works (regression).
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(100u));
        }

        // Fails if: a future refactor breaks the negative case and spuriously
        // routes unrelated vessels to committed-clone.
        [Fact]
        public void TryFindCommittedTreeMatchingVessel_FocusedPidIsUnrelated_ReturnsFalse()
        {
            var tree = MakeTree("rec_active");
            tree.Id = "tree_unrelated";
            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100u;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 999u;

            AddTreeToCommittedStore(tree);

            // A PID that matches neither VesselPersistentId nor
            // SpawnedVesselPersistentId routes to standalone (returns false).
            Assert.False(ParsekFlight.TryFindCommittedTreeMatchingVessel(7777u));
        }

        // Fails if: the spawn-PID check inadvertently fires when
        // VesselSpawned is false (e.g. a freshly captured recording whose
        // SpawnedVesselPersistentId is stale from a prior commit but
        // VesselSpawned is currently false).
        [Fact]
        public void TryFindCommittedTreeMatchingVessel_VesselSpawnedFalse_DoesNotMatchSpawnedPid()
        {
            var tree = MakeTree("rec_active");
            tree.Id = "tree_unspawned";
            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100u;
            tree.Recordings["rec_active"].VesselSpawned = false;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 999u;

            AddTreeToCommittedStore(tree);

            // 999u is set but VesselSpawned is false — the spawn-PID gate
            // must require both VesselSpawned=true AND SpawnedVesselPersistentId
            // != 0 before treating it as a live-vessel match.
            Assert.False(ParsekFlight.TryFindCommittedTreeMatchingVessel(999u));
            // Direct VesselPersistentId match still works.
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(100u));
        }

        // Fails if: the out-param overload of
        // TryFindCommittedTreeMatchingVessel stops returning the matched tree,
        // or the bool overloads stop delegating to it (the in-bubble
        // committed-clone Bounded fix Case C relies on the Prefix getting the
        // matched tree back so it can compare its id against the live active
        // tree id). Pins: (1) the out-param overload yields the matched tree
        // for a committed-spawned recording, (2) matched non-null <=> bool
        // true, and (3) a non-match yields null + false.
        [Fact]
        public void TryFindCommittedTreeMatchingVessel_OutParam_ReturnsMatchedTree_AndBoolOverloadsDelegate()
        {
            // Committed tree whose recording has the spawned-vessel form:
            // VesselPersistentId=100 (recording-time PID), and
            // SpawnedVesselPersistentId=999 (live PID minted at spawn time).
            var tree = MakeTree("rec_active");
            tree.Id = "tree_outparam";
            tree.Recordings["rec_active"].TreeId = tree.Id;
            tree.Recordings["rec_active"].VesselPersistentId = 100u;
            tree.Recordings["rec_active"].VesselSpawned = true;
            tree.Recordings["rec_active"].SpawnedVesselPersistentId = 999u;
            tree.Recordings["rec_active"].TerminalStateValue = TerminalState.Orbiting;

            AddTreeToCommittedStore(tree);

            // Spawned-PID match: out-param yields the matched tree, bool true.
            RecordingTree matchedSpawned;
            bool spawnedHit = ParsekFlight.TryFindCommittedTreeMatchingVessel(
                999u, liveGuid: null, out matchedSpawned);
            Assert.True(spawnedHit);
            Assert.NotNull(matchedSpawned);
            Assert.Same(tree, matchedSpawned);

            // Direct VesselPersistentId match also yields the same tree.
            RecordingTree matchedDirect;
            bool directHit = ParsekFlight.TryFindCommittedTreeMatchingVessel(
                100u, liveGuid: null, out matchedDirect);
            Assert.True(directHit);
            Assert.Same(tree, matchedDirect);

            // Bool overloads delegate: matched non-null <=> bool true. Both
            // the (pid) and (pid, guid) bool overloads must agree with the
            // out-param result for the same inputs.
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(999u));
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(999u, null));
            Assert.True(ParsekFlight.TryFindCommittedTreeMatchingVessel(100u));

            // Non-match: out-param is null and bool is false (matched non-null
            // <=> bool true holds on the negative side too).
            RecordingTree matchedMiss;
            bool missHit = ParsekFlight.TryFindCommittedTreeMatchingVessel(
                7777u, liveGuid: null, out matchedMiss);
            Assert.False(missHit);
            Assert.Null(matchedMiss);
            Assert.False(ParsekFlight.TryFindCommittedTreeMatchingVessel(7777u));
        }
    }
}
