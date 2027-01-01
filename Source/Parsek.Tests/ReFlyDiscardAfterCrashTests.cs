using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A re-flown ship that crashed leaves nothing live: the attempt's finished tree waits in the
    /// pending slot under the id of the committed mission. Discard Re-fly and Retry both cancel the
    /// attempt, so no later commit may find that tree (rewind design 6.14).
    /// </summary>
    [Collection("Sequential")]
    public class ReFlyDiscardAfterCrashTests : IDisposable
    {
        private const string TreeId = "tree-mission";
        private const string OriginId = "rec-stage";
        private const string ForkId = "rec-fork";
        private const string DebrisId = "rec-debris";
        private const string SessionId = "sess-crash";
        private const string RpId = "rp-split";
        private const string CrashBranchId = "bp-crash";

        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes originalScene;

        public ReFlyDiscardAfterCrashTests()
        {
            originalScene = HighLogic.LoadedScene;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ResetAll();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = true };
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            ResetAll();
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RevertInterceptor.ResetTestOverrides();
            ReFlyRevertDialog.ResetForTesting();
            DiscardReFlyLoadIntent.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            CommittedTreeRestoreAttempt.ResetForTesting();
            Parsek.Logistics.RouteEventLog.ResetForTesting();
            RevertDetector.ResetForTesting();
            VesselIdTables.ResetForTesting();
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            ParsekScenario.MergeDialogPending = false;
        }

        // ---------- the story: a mission of one crashed stage, re-flown and crashed again ----------

        private static Recording Rec(string id, string treeId, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselName = id,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin", altitude = 900 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin", altitude = 100 });
            return rec;
        }

        private static RecordingTree Tree(string id, params Recording[] recordings)
        {
            var tree = new RecordingTree
            {
                Id = id,
                TreeName = "Mission " + id,
                RootRecordingId = recordings[0].RecordingId,
                ActiveRecordingId = recordings[recordings.Length - 1].RecordingId,
            };
            foreach (Recording rec in recordings)
                tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static RecordingTree CommitMission()
        {
            Recording stage = Rec(OriginId, TreeId, 100, 150);
            RecordingTree mission = Tree(TreeId, stage);
            RecordingStore.AddCommittedTreeForTesting(mission);
            RecordingStore.AddCommittedInternal(stage);
            return mission;
        }

        /// <summary>
        /// The attempt's tree as the crash finishes it: the stage, the fork that replaced it, and a
        /// piece that broke off, recorded with the default merge state.
        /// </summary>
        private static RecordingTree CrashedAttempt()
        {
            Recording fork = Rec(ForkId, TreeId, 100, 180);
            fork.MergeState = MergeState.NotCommitted;
            fork.CreatingSessionId = SessionId;
            fork.ProvisionalForRpId = RpId;
            fork.SupersedeTargetId = OriginId;
            fork.ChildBranchPointId = CrashBranchId;
            Recording debris = Rec(DebrisId, TreeId, 180, 190);
            debris.IsDebris = true;
            debris.ParentBranchPointId = CrashBranchId;
            RecordingTree tree = Tree(TreeId, Rec(OriginId, TreeId, 100, 150), debris, fork);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = CrashBranchId,
                UT = 180,
                Type = BranchPointType.Breakup,
                ParentRecordingIds = new List<string> { ForkId },
                ChildRecordingIds = new List<string> { DebrisId },
            });
            RecordingStore.AddProvisional(fork);
            return tree;
        }

        private static RewindPoint Rp() => new RewindPoint
        {
            RewindPointId = RpId,
            BranchPointId = "bp-split",
            UT = 100,
            QuicksaveFilename = RpId + ".sfs",
            SessionProvisional = true,
            CreatingSessionId = SessionId,
            ChildSlots = new List<ChildSlot>
            {
                new ChildSlot { SlotIndex = 0, OriginChildRecordingId = OriginId, Controllable = true },
            },
        };

        private static ReFlySessionMarker StartSession(bool withRewindPoint = true)
        {
            var marker = new ReFlySessionMarker
            {
                SessionId = SessionId,
                TreeId = TreeId,
                ActiveReFlyRecordingId = ForkId,
                OriginChildRecordingId = OriginId,
                SupersedeTargetId = OriginId,
                RewindPointId = RpId,
                InvokedUT = 100,
                InPlaceContinuation = true,
                PreSessionBranchPointIds = new List<string>(),
            };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RewindPoints = withRewindPoint ? new List<RewindPoint> { Rp() } : new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                ActiveReFlySessionMarker = marker,
            });
            return marker;
        }

        private static void WireDiscard(bool quicksaveExists = true)
        {
            RevertInterceptor.DiscardReFlyQuicksaveExistsForTesting = _ => quicksaveExists;
            RevertInterceptor.DiscardReFlyLoadGameForTesting = (rp, name) => { };
            RevertInterceptor.DiscardReFlyLoadSceneForTesting = (scene, facility) => { };
            RevertInterceptor.ScreenMessagePostForTesting = msg => { };
        }

        private static string[] MissionRecordings() =>
            RecordingStore.FindCommittedTreeById(TreeId)?.Recordings.Keys.OrderBy(k => k).ToArray();

        private static void AssertTheMissionIsAsBefore()
        {
            Assert.Equal(new[] { OriginId }, MissionRecordings());
            Assert.Empty(RecordingStore.FindCommittedTreeById(TreeId).BranchPoints);
            Assert.DoesNotContain(RecordingStore.CommittedRecordings,
                r => r.RecordingId == ForkId || r.RecordingId == DebrisId);
        }

        private bool Logged(string tag, params string[] texts) =>
            logLines.Exists(l => l.Contains("[" + tag + "]") && texts.All(l.Contains));

        // ================= Discard =================

        // catches: the Space Center's commit replacing the mission with the discarded attempt's
        // tree, its debris included, after its files were deleted.
        [Theory]
        [InlineData(RevertTarget.Launch)]
        [InlineData(RevertTarget.Prelaunch)]
        public void DiscardAfterACrash_LeavesTheMissionAsItWas(object target)
        {
            CommitMission();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession();
            WireDiscard();

            RevertInterceptor.DiscardReFlyHandler(marker, (RevertTarget)target);

            Assert.False(PendingTreeSlot.HasPendingTree);
            ParsekScenario.AutoCommitPendingTreeOutsideFlight("scene-exit");
            AssertTheMissionIsAsBefore();
        }

        // catches: a discard that ends the session and then cannot load leaves the player in
        // flight, and leaving the flight later commits the discarded attempt.
        [Theory]
        [InlineData("no rewind point")]
        [InlineData("no quicksave")]
        [InlineData("scene did not open")]
        public void DiscardThatCouldNotLoad_LeavesNothingToCommitLater(string why)
        {
            CommitMission();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession(withRewindPoint: why != "no rewind point");
            WireDiscard(quicksaveExists: why != "no quicksave");
            if (why == "scene did not open")
            {
                RevertInterceptor.DiscardReFlyDispatchSceneResultForTesting = (_, __) => false;
                VesselIdTables.ClearForTesting = () => { };
                VesselIdTables.RefillForTesting = _ => { };
            }

            RevertInterceptor.DiscardReFlyHandler(marker);

            Assert.True(Logged("ReFlySession", "End reason=discardReFly", "dispatched=false"));
            Assert.False(PendingTreeSlot.HasPendingTree);
            ParsekScenario.AutoCommitPendingTreeOutsideFlight("scene-exit");
            AssertTheMissionIsAsBefore();
        }

        // catches: emptying the slot when it holds the only copy of the mission. It goes back to the
        // timeline without the attempt, and stays there when the scene then does not open: no live
        // tree exists that would commit it later.
        [Theory]
        [InlineData("loads")]
        [InlineData("no rewind point")]
        [InlineData("no quicksave")]
        [InlineData("scene did not open")]
        public void DiscardWithNoCommittedCopy_PutsTheMissionBack(string why)
        {
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession(withRewindPoint: why != "no rewind point");
            WireDiscard(quicksaveExists: why != "no quicksave");
            if (why == "scene did not open")
            {
                RevertInterceptor.DiscardReFlyDispatchSceneResultForTesting = (_, __) => false;
                VesselIdTables.ClearForTesting = () => { };
                VesselIdTables.RefillForTesting = _ => { };
            }

            RevertInterceptor.DiscardReFlyHandler(marker);

            Assert.False(PendingTreeSlot.HasPendingTree);
            AssertTheMissionIsAsBefore();
        }

        // catches: another ship's flight took the slot during the Re-Fly and the crashed attempt was
        // parked beside it, where the discard did not look. The other flight is not the attempt's.
        [Fact]
        public void DiscardWhileTheAttemptIsParked_DropsItAndKeepsTheOtherFlight()
        {
            CommitMission();
            ReFlySessionMarker marker = StartSession();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            TreeCommitService.StashPendingTree(Tree("tree-other", Rec("rec-other", "tree-other", 181, 200)));
            Assert.Equal(TreeId, PendingTreeSlot.SavedPendingTreeDuringActiveRestore?.Id);
            WireDiscard();

            RevertInterceptor.DiscardReFlyHandler(marker);

            Assert.False(PendingTreeSlot.HasSavedPendingTreeDuringActiveRestore);
            Assert.Equal("tree-other", PendingTreeSlot.PendingTree?.Id);
            Assert.True(Logged("MergeDialog", "PruneActiveReFlyAttemptOwnedTopology", "attemptIds=2", "deletedFiles=2"));
            ParsekScenario.AutoCommitPendingTreeOutsideFlight("scene-exit");
            AssertTheMissionIsAsBefore();
        }

        // catches: an autosave between the crash and the discard wrote the attempt as pending, and
        // the landed load brought it back into the emptied slot and committed it.
        [Fact]
        public void SaveWrittenAfterTheCrash_DoesNotBringTheDiscardedAttemptBack()
        {
            CommitMission();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession();
            var save = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(save);
            Assert.Contains(save.GetNodes("RECORDING_TREE"), ParsekScenario.IsPendingTreeNode);
            WireDiscard();

            RevertInterceptor.DiscardReFlyHandler(marker);
            bool restored = ParsekScenario.TryRestorePendingTreeNode(save);

            Assert.False(restored);
            Assert.True(Logged("Scenario", "is the attempt of a Re-Fly that has ended", "fork=" + ForkId));
            ParsekScenario.AutoCommitPendingTreeOutsideFlight("scene-exit");
            AssertTheMissionIsAsBefore();
        }

        [Theory]
        [InlineData(true, false, true, true)]
        [InlineData(false, false, true, false)] // the only copy of the mission
        [InlineData(true, true, true, false)]   // the session goes on
        [InlineData(true, false, false, false)] // no attempt in it: a flight of its own
        public void IsCopyOfEndedReFlyAttempt_Table(
            bool committed, bool reFlyLive, bool holdsFork, bool expected)
        {
            RecordingTree tree = CrashedAttempt();
            if (!holdsFork)
                tree.Recordings[ForkId].MergeState = MergeState.CommittedProvisional;

            Assert.Equal(expected,
                ParsekScenario.IsCopyOfEndedReFlyAttempt(tree, committed, reFlyLive, out string forkId));
            Assert.Equal(expected ? ForkId : null, forkId);
        }

        // A tree of another mission that waits in either slot is not the attempt's.
        [Fact]
        public void Release_LeavesOtherMissionsAlone()
        {
            CommitMission();
            ReFlySessionMarker marker = StartSession();
            TreeCommitService.StashPendingTree(Tree("tree-other", Rec("rec-other", "tree-other", 181, 200)));

            Assert.False(MergeDialog.ReleaseAttemptTreeFromPendingSlots(
                marker, new HashSet<string> { ForkId }, "test"));

            Assert.Equal("tree-other", PendingTreeSlot.PendingTree?.Id);
            Assert.True(Logged("MergeDialog", "ReleaseAttemptTreeFromPendingSlots", "does not wait in a pending slot"));
        }

        // A plain rewind ends the session too, and keeps the pending slots over its load.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RewindAfterACrash_LeavesNoAttemptToCommit(bool parked)
        {
            CommitMission();
            StartSession();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            if (parked)
                TreeCommitService.StashPendingTree(Tree("tree-other", Rec("rec-other", "tree-other", 181, 200)));

            Assert.True(MergeDialog.TryDiscardLiveReFlySessionForRewind(null, "test", out _, out _));

            Assert.False(PendingTreeSlot.HasSavedPendingTreeDuringActiveRestore);
            Assert.Equal(parked ? "tree-other" : null, PendingTreeSlot.PendingTree?.Id);
            Assert.True(Logged("ReFlySession", "End reason=discardReFlyForRewind", "attemptIds=2"));
            AssertTheMissionIsAsBefore();
        }

        // ================= Retry =================

        // catches: the crashed attempt's tree staying in the slot over a Retry. The next attempt is
        // then attached to it, so its merge commits the first attempt's debris.
        [Fact]
        public void RetryAfterACrash_StartsWithoutTheCrashedAttempt()
        {
            CommitMission();
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession();
            bool pendingAtStart = true;
            string[] missionAtStart = null;
            RevertInterceptor.RewindInvokeStartForTesting = (rp, slot) =>
            {
                pendingAtStart = PendingTreeSlot.HasPendingTree;
                missionAtStart = RewindInvoker.FindTreeForReFlyFork(TreeId)?.Recordings.Keys.ToArray();
            };

            RevertInterceptor.RetryHandler(marker);

            Assert.False(pendingAtStart);
            Assert.Equal(new[] { OriginId }, missionAtStart);
        }

        [Fact]
        public void RetryAfterACrash_WithNoCommittedCopy_PutsTheMissionBack()
        {
            TreeCommitService.StashPendingTree(CrashedAttempt());
            ReFlySessionMarker marker = StartSession();
            RevertInterceptor.RewindInvokeStartForTesting = (rp, slot) => { };

            RevertInterceptor.RetryHandler(marker);

            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.Equal(new[] { OriginId }, MissionRecordings());
        }
    }
}
