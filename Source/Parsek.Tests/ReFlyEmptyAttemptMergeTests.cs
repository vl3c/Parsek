using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The merge of a Re-Fly attempt that recorded nothing (todo EMPTY-REFLY-LEAVES-A-ROW): the
    /// attempt leaves no row, no crew row and no file, the rewind point and Fly stay, and a
    /// crash at any step loads clean.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlyEmptyAttemptMergeTests : IDisposable
    {
        private const string Attempt = "rec_provisional";
        private const string Sess = "sess_empty";

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> steps = new List<string>();
        private readonly bool priorStoreSuppress;
        private bool saveSucceeds = true;

        public ReFlyEmptyAttemptMergeTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ResetAll();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            RecordingStore.SaveGameForTesting = (name, folder, mode) =>
            {
                steps.Add("save:" + name + ":listed=" + IsListed(Attempt)
                    + ":marker=" + (ParsekScenario.Instance.ActiveReFlySessionMarker != null));
                return saveSucceeds ? "saved" : null;
            };
            MergeJournalOrchestrator.DurableSaveForTesting = label => steps.Add("journal:" + label);
            MergeJournalOrchestrator.RecalcAfterMarkerClearedForTesting = reason => steps.Add("recalc");
            MergeJournalOrchestrator.PostMergeOptimizationPassForTesting = route => steps.Add("optimize");
        }

        public void Dispose()
        {
            ResetAll();
            RecordingStore.SuppressLogging = priorStoreSuppress;
        }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            MergeJournalOrchestrator.ResetTestOverrides();
            RecordingStore.SaveGameForTesting = null;
            ReFlyMergeDominance.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RewindContext.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ReFlyProvisionalRetirement.ResetForTesting();
        }

        // ---------------------------------------------------------------- fixture

        private static bool IsListed(string id) =>
            RecordingStore.CommittedRecordings.Any(r => r.RecordingId == id);

        private static Recording Rec(string id, MergeState state, TerminalState terminal, params double[] uts)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = "tree_1",
                MergeState = state,
                TerminalStateValue = terminal,
                ParentBranchPointId = "bp_stage",
                ExplicitStartUT = uts.Length > 0 ? uts[0] : 0.0,
                ExplicitEndUT = uts.Length > 0 ? uts[uts.Length - 1] : 0.0,
            };
            foreach (double ut in uts)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            return rec;
        }

        /// <summary>
        /// The state at the merge click: a safe ship and a crashed booster behind one rewind
        /// point, and the attempt still in the flat list after the prune took it out of the
        /// pending tree.
        /// </summary>
        private RecordingTree InstallSession(out Recording origin, out Recording attempt, bool pruned = true)
        {
            origin = Rec("rec_origin", MergeState.Immutable, TerminalState.Orbiting, 100.0, 250.0);
            var booster = Rec("rec_booster", MergeState.CommittedProvisional, TerminalState.Destroyed, 100.0, 180.0);
            attempt = Rec(Attempt, MergeState.NotCommitted, TerminalState.Orbiting);
            attempt.CreatingSessionId = Sess;
            attempt.ProvisionalForRpId = "rp_1";
            attempt.SupersedeTargetId = "rec_origin";
            attempt.GhostVisualSnapshot = LedgerCommitRowBuildTests.CrewSnapshot("Jebediah Kerman");

            var tree = new RecordingTree
            {
                Id = "tree_1",
                TreeName = "B9",
                RootRecordingId = "rec_launch",
                ActiveRecordingId = Attempt,
            };
            var launch = Rec("rec_launch", MergeState.Immutable, TerminalState.Orbiting, 0.0, 100.0);
            launch.ParentBranchPointId = null;
            launch.ChildBranchPointId = "bp_stage";
            tree.AddOrReplaceRecording(launch);
            tree.AddOrReplaceRecording(origin);
            tree.AddOrReplaceRecording(booster);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_stage",
                RewindPointId = "rp_1",
                ParentRecordingIds = new List<string> { "rec_launch" },
                ChildRecordingIds = new List<string> { "rec_origin", "rec_booster" },
            });
            RecordingStore.AddProvisional(attempt);

            var marker = new ReFlySessionMarker
            {
                SessionId = Sess,
                TreeId = "tree_1",
                ActiveReFlyRecordingId = Attempt,
                OriginChildRecordingId = "rec_origin",
                SupersedeTargetId = "rec_origin",
                RewindPointId = "rp_1",
                RewindPointUT = 100.0,
                InvokedUT = 100.0,
                PreSessionBranchPointIds = new List<string> { "bp_stage" },
            };
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = "rp_1",
                        BranchPointId = "bp_stage",
                        UT = 100.0,
                        FocusSlotIndex = 0,
                        ChildSlots = new List<ChildSlot>
                        {
                            new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rec_origin", Controllable = true },
                            new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "rec_booster", Controllable = true },
                        },
                    },
                },
                ActiveReFlySessionMarker = marker,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            if (pruned)
                ReFlyProvisionalRetirement.Note(marker, attempt, "test-prune");
            else
            {
                tree.AddOrReplaceRecording(attempt);
                tree.BranchPoints[0].ChildRecordingIds.Add(Attempt);
            }
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            PendingTreeSlot.StashPendingTree(tree);

            Ledger.AddAction(new GameAction
            {
                Type = GameActionType.KerbalAssignment,
                ActionId = "crew_attempt",
                UT = 0.0,
                RecordingId = Attempt,
                KerbalName = "Jebediah Kerman",
            });
            return tree;
        }

        private static void Merge(RecordingTree tree, bool seal = false)
        {
            MergeDialog.MergeCommit(tree, new Dictionary<string, bool>(), 0,
                playerRequestedSeal: seal, refreshQuicksaveAfterCommit: false);
        }

        // ---------------------------------------------------------------- the merge

        // catches: the journaled merge writing the attempt back into the tree as an empty row.
        [Fact]
        public void Merge_OfAnEmptyAttempt_LeavesNoRow_AndKeepsTheRewindPointAndFly()
        {
            Recording origin, attempt;
            RecordingTree tree = InstallSession(out origin, out attempt);

            Merge(tree);

            Assert.Equal(new[] { "rec_booster", "rec_launch", "rec_origin" },
                RecordingStore.CommittedRecordings.Select(r => r.RecordingId).OrderBy(x => x).ToArray());
            RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
            Assert.False(committed.Recordings.ContainsKey(Attempt));
            Assert.Equal(new[] { "rec_origin", "rec_booster" },
                Assert.Single(committed.BranchPoints).ChildRecordingIds.ToArray());
            Assert.Equal("rec_origin", committed.ActiveRecordingId);

            ParsekScenario scenario = ParsekScenario.Instance;
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Null(scenario.ActiveMergeJournal);
            Assert.Empty(scenario.RecordingSupersedes);
            Assert.Empty(scenario.LedgerTombstones);
            RewindPoint rp = Assert.Single(scenario.RewindPoints);
            Assert.False(rp.ChildSlots[0].SealedForGood);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding,
                RecordingsTableUI.ResolveReFlyColumnAction(origin));
            Assert.Contains(logLines, l => l.Contains("[MergeDialog]")
                && l.Contains("Empty Re-Fly attempt taken off the timeline rec=" + Attempt));
            Assert.Contains(logLines, l => l.Contains("[Supersede]")
                && l.Contains("outcome=concluded-no-supersede") && l.Contains("crewRowsRemoved=1"));
        }

        // catches: the attempt's crew row staying in the ledger, tagged or untagged.
        [Fact]
        public void Merge_OfAnEmptyAttempt_LeavesNoCrewRow()
        {
            RecordingTree tree = InstallSession(out _, out _);

            Merge(tree);

            Assert.DoesNotContain(Ledger.Actions, a => a.RecordingId == Attempt);
            Assert.DoesNotContain(Ledger.Actions, a => a.ActionId == "crew_attempt");
        }

        // catches: an award of the attempt lost with its recording (the player merged).
        [Fact]
        public void Merge_OfAnEmptyAttempt_KeepsItsOtherLedgerRowsUntagged()
        {
            RecordingTree tree = InstallSession(out _, out _);
            Ledger.AddAction(new GameAction
            {
                Type = GameActionType.FundsEarning,
                ActionId = "award",
                UT = 120.0,
                RecordingId = Attempt,
                FundsAwarded = 500f,
            });

            Merge(tree);

            GameAction award = Assert.Single(Ledger.Actions, a => a.ActionId == "award");
            Assert.True(string.IsNullOrEmpty(award.RecordingId));
        }

        // catches: a merge that is not on disk when the player quits, a half state saved with
        // the marker still live, and a journal opened for a merge that writes nothing.
        [Fact]
        public void Merge_OfAnEmptyAttempt_SavesOnceAfterEverythingIsDone()
        {
            RecordingTree tree = InstallSession(out _, out _);

            Merge(tree);

            Assert.Equal(new[] { "recalc", "optimize", "save:persistent:listed=False:marker=False" },
                steps.ToArray());
        }

        // catches: Merge & Seal of an empty attempt that leaves the slot open.
        [Fact]
        public void MergeAndSeal_OfAnEmptyAttempt_SealsTheSlotOfTheShipThatStays()
        {
            Recording origin;
            RecordingTree tree = InstallSession(out origin, out _);

            Merge(tree, seal: true);

            Assert.Contains(logLines, l => l.Contains("sealed re-fly slot after merge rec=rec_origin"));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(origin));
        }

        // catches: a real attempt taken off the timeline.
        [Theory]
        [InlineData("points")]
        [InlineData("surface")]
        [InlineData("branch")]
        [InlineData("second-recording")]
        public void Detach_KeepsAnAttemptThatHoldsAnything(string what)
        {
            Recording attempt;
            RecordingTree tree = InstallSession(out _, out attempt);
            RecordingStore.AddCommittedTreeForTesting(tree);
            if (what == "points")
                attempt.Points.Add(new TrajectoryPoint { ut = 110.0, bodyName = "Kerbin" });
            else if (what == "surface")
                attempt.SurfacePos = new SurfacePosition { body = "Kerbin" };
            else if (what == "branch")
                attempt.ChildBranchPointId = "bp_eva";
            else
            {
                var walker = Rec("rec_eva", MergeState.NotCommitted, TerminalState.Landed, 105.0, 110.0);
                walker.CreatingSessionId = Sess;
                tree.AddOrReplaceRecording(walker);
            }

            Assert.False(MergeDialog.DetachEmptyReFlyAttempt(
                ParsekScenario.Instance.ActiveReFlySessionMarker));

            Assert.True(IsListed(Attempt));
            Assert.Contains(logLines, l => l.Contains("Empty Re-Fly attempt kept for the journaled merge"));
        }

        // An attempt no prune retired is merged as before.
        [Fact]
        public void Detach_WithoutAPruneNote_DoesNothing()
        {
            InstallSession(out _, out _, pruned: false);

            Assert.False(MergeDialog.DetachEmptyReFlyAttempt(
                ParsekScenario.Instance.ActiveReFlySessionMarker));
            Assert.False(MergeDialog.DetachEmptyReFlyAttempt(null));
            Assert.True(IsListed(Attempt));
        }

        // ---------------------------------------------------------------- files and crashes

        // catches: the attempt's files deleted while the save on disk still names them, and
        // files left behind after a good save.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Merge_DeletesTheAttemptsFiles_OnlyAfterAGoodSave(bool saved)
        {
            saveSucceeds = saved;
            RecordingTree tree = InstallSession(out _, out _);

            Merge(tree);

            Assert.Contains(logLines, l => l.Contains("Empty Re-Fly attempt concluded")
                && l.Contains("saved=" + saved) && l.Contains("filesRemoved=" + saved));
            // The session is over in memory either way; the next save writes it.
            Assert.Null(ParsekScenario.Instance.ActiveReFlySessionMarker);
            Assert.False(IsListed(Attempt));
        }

        // A crash before the save: disk holds the attempt NotCommitted under its live marker,
        // the state any crash during a Re-Fly leaves. The session goes on; nothing is lost.
        [Fact]
        public void CrashBeforeTheSave_TheNextLoadGoesOnWithTheSession()
        {
            Recording origin;
            RecordingTree tree = InstallSession(out origin, out _, pruned: false);
            PendingTreeSlot.ResetForTesting();
            RecordingStore.AddRecordingWithTreeForTesting(origin, "tree_1");
            RecordingStore.AddRecordingWithTreeForTesting(tree.Recordings["rec_booster"], "tree_1");
            RecordingStore.AddCommittedTreeForTesting(tree);

            LoadTimeSweep.Run();

            ParsekScenario scenario = ParsekScenario.Instance;
            Assert.Equal(Attempt, scenario.ActiveReFlySessionMarker?.ActiveReFlyRecordingId);
            Assert.Single(scenario.RewindPoints);
            Assert.Empty(scenario.RecordingSupersedes);
            Assert.True(IsListed(Attempt));
            Assert.Equal(MergeState.NotCommitted,
                RecordingStore.CommittedRecordings.Single(r => r.RecordingId == Attempt).MergeState);

            // The merge the player answers again ends it.
            ReFlyProvisionalRetirement.Note(
                scenario.ActiveReFlySessionMarker, tree.Recordings[Attempt], "test-prune");
            Assert.True(MergeDialog.DetachEmptyReFlyAttempt(scenario.ActiveReFlySessionMarker));
            Assert.Equal(new[] { "rec_origin", "rec_booster" },
                tree.BranchPoints[0].ChildRecordingIds.ToArray());
            Assert.Equal("rec_origin", tree.ActiveRecordingId);
            Assert.False(tree.Recordings.ContainsKey(Attempt));
            MergeDialog.TryCommitReFlySupersede();
            AssertCleanAfterLoad(origin);
        }

        // The marker without its recording (a save taken between the two in-memory steps).
        [Fact]
        public void MarkerWithoutItsAttempt_TheNextLoadKeepsTheShipAndItsRewindPoint()
        {
            Recording origin;
            RecordingTree tree = InstallSession(out origin, out _);
            PendingTreeSlot.ResetForTesting();
            RecordingStore.AddRecordingWithTreeForTesting(origin, "tree_1");
            RecordingStore.AddRecordingWithTreeForTesting(tree.Recordings["rec_booster"], "tree_1");
            RecordingStore.AddCommittedTreeForTesting(tree);
            Assert.True(MergeDialog.DetachEmptyReFlyAttempt(
                ParsekScenario.Instance.ActiveReFlySessionMarker));
            ReFlyProvisionalRetirement.ResetForTesting();

            LoadTimeSweep.Run();

            AssertCleanAfterLoad(origin);
        }

        private static void AssertCleanAfterLoad(Recording origin)
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Empty(scenario.RecordingSupersedes);
            Assert.Single(scenario.RewindPoints);
            Assert.True(IsListed("rec_origin"));
            Assert.True(IsListed("rec_booster"));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding,
                RecordingsTableUI.ResolveReFlyColumnAction(origin));
        }
    }
}
