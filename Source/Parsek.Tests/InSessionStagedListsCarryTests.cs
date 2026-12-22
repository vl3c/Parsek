using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// QUICKLOAD-REFLY-LISTS-REVERT-WHILE-RECORDINGS-STAY (roadmap TA-1): an in-session load keeps
    /// the committed recordings and the ledger in memory, so the Re-Fly bookkeeping that indexes
    /// them (supersede rows, rewind retirements, tombstones, the merge journal, committed trees'
    /// rewind points, and on a Discard Re-fly the marker) comes from memory too, through
    /// <see cref="InSessionStagedStateHandoff"/>. Each cell drives the production OnLoad sequence
    /// headlessly: the old instance's capture (the method <c>OnDestroy</c> calls), the staging
    /// load of the loaded node, the plain-rewind carries, step A, the tree restore's detach where
    /// the case has one, step B and, where the case needs it, <see cref="LoadTimeSweep.Run"/>.
    /// The OnLoad order itself is pinned by <see cref="InSessionHandoffWiringGateTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class InSessionStagedListsCarryTests : IDisposable
    {
        private const string SaveFolder = "insession-carry-test";
        private const string TreeId = "tree_t";
        private const string OriginId = "rec_a";
        private const string ForkId = "rec_a_prime";
        private const string DeathActionId = "act_a_death";
        private const string SessionS = "sess_s";

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> deletedRpIds = new List<string>();
        private readonly GameScenes previousScene;
        private string currentSaveFolder;
        private string tempSaveRoot;
        private readonly bool previousInitialLoadDone;
        private readonly bool priorStoreSuppress;

        public InSessionStagedListsCarryTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = false;
            GameStateStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            ResetAll();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            RewindPointReaper.ReleaseQuicksaveForTesting = rpId =>
            {
                deletedRpIds.Add(rpId);
                return true;
            };

            previousScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            currentSaveFolder = SaveFolder;
            InSessionStagedStateHandoff.SaveFolderProviderForTesting = () => currentSaveFolder;
            previousInitialLoadDone = InitialLoadDone;
            InitialLoadDone = true;
        }

        public void Dispose()
        {
            if (tempSaveRoot != null)
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                try { Directory.Delete(tempSaveRoot, true); } catch { }
            }
            InitialLoadDone = previousInitialLoadDone;
            HighLogic.LoadedScene = previousScene;
            ResetAll();
            KspStatePatcher.ResetForTesting();
            RecordingsTableUI.ClearAllRewindSlotCanInvokeLogState();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            RewindLauncher.ResetRewindFlags();
            RewindContext.ResetForTesting();
            RewindInvokeContext.Clear();
            InSessionStagedStateHandoff.ResetForTesting();
            DiscardReFlyLoadIntent.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.PendingScienceSubjects.Clear();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindPointReaper.ResetTestOverrides();
            MarkerValidator.ResetTestOverrides();
            RevertInterceptor.ResetTestOverrides();
            ReFlyRevertDialog.ResetForTesting();
            TreeDiscardPurge.ResetTestOverrides();
            RecordingStore.SaveGameForTesting = null;
            RevertDetector.ResetForTesting();
            ParsekScenario.ClearPendingQuickloadResumeContext();
            ParsekScenario.ClearRestoredQuicksaveTreeFactsForTesting();
            ParsekScenario.pendingActiveTreeResumeRewindSave = null;
            ParsekFileCollector.ResetForTesting();
        }

        private static bool InitialLoadDone
        {
            get => (bool)InitialLoadDoneField.GetValue(null);
            set => InitialLoadDoneField.SetValue(null, value);
        }

        private static FieldInfo InitialLoadDoneField
        {
            get
            {
                FieldInfo f = typeof(ParsekScenario).GetField(
                    "initialLoadDone", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(f);
                return f;
            }
        }

        // ---------- fixture builders ----------------------------------------

        private static Recording Rec(string id, double startUT, MergeState state, string treeId = TreeId)
        {
            var rec = new Recording { RecordingId = id, VesselName = id, MergeState = state, TreeId = treeId };
            rec.Points.Add(new TrajectoryPoint { ut = startUT });
            rec.Points.Add(new TrajectoryPoint { ut = startUT + 10.0 });
            return rec;
        }

        /// <summary>A committed tree holding <paramref name="recs"/> and one branch point per rewind point id.</summary>
        private static RecordingTree InstallCommittedTree(string treeId, string[] rewindPointIds, params Recording[] recs)
        {
            var tree = BuildTree(treeId, rewindPointIds, recs);
            foreach (var rec in recs)
                RecordingStore.AddRecordingWithTreeForTesting(rec, treeId);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        private static RecordingTree BuildTree(string treeId, string[] rewindPointIds, params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Test_" + treeId,
                RootRecordingId = recs.Length > 0 ? recs[0].RecordingId : null,
            };
            foreach (var rec in recs)
            {
                rec.TreeId = treeId;
                tree.AddOrReplaceRecording(rec);
            }
            if (rewindPointIds != null)
            {
                foreach (string rpId in rewindPointIds)
                {
                    tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = BpFor(rpId),
                        Type = BranchPointType.JointBreak,
                        RewindPointId = rpId,
                    });
                }
            }
            return tree;
        }

        private static string BpFor(string rpId) => "bp_" + rpId;

        private static RewindPoint Rp(string id, bool sessionProvisional = false, string creatingSessionId = null,
            double ut = 50.0, string originId = OriginId)
        {
            return new RewindPoint
            {
                RewindPointId = id,
                BranchPointId = BpFor(id),
                UT = ut,
                QuicksaveFilename = id + ".sfs",
                SessionProvisional = sessionProvisional,
                CreatingSessionId = creatingSessionId,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = originId, Controllable = true },
                },
            };
        }

        private static RecordingSupersedeRelation Rel(string id, string oldId, string newId)
        {
            return new RecordingSupersedeRelation
            {
                RelationId = id,
                OldRecordingId = oldId,
                NewRecordingId = newId,
                UT = 60.0,
                CreatedRealTime = "2026-10-06T00:00:00.0000000Z",
            };
        }

        private static LedgerTombstone Tomb(string id, string actionId, string retiringId)
        {
            return new LedgerTombstone
            {
                TombstoneId = id,
                ActionId = actionId,
                RetiringRecordingId = retiringId,
                UT = 60.0,
                CreatedRealTime = "2026-10-06T00:00:00.0000000Z",
            };
        }

        private static ReFlySessionMarker Marker(string sessionId, string activeId, string originId, string rpId)
        {
            return new ReFlySessionMarker
            {
                SessionId = sessionId,
                TreeId = TreeId,
                ActiveReFlyRecordingId = activeId,
                OriginChildRecordingId = originId,
                RewindPointId = rpId,
                InvokedUT = 55.0,
                InvokedRealTime = "2026-10-06T00:00:00.000Z",
            };
        }

        /// <summary>
        /// <see cref="Marker"/> as <c>RewindInvoker.AtomicMarkerWrite</c> writes it: the branch points the
        /// tree held when the session started (<c>SnapshotTreeBranchPointIds</c>), never null.
        /// </summary>
        private static ReFlySessionMarker ProductionMarker(string sessionId, string activeId, string originId,
            string rpId, params string[] preSessionBranchPointIds)
        {
            var marker = Marker(sessionId, activeId, originId, rpId);
            marker.PreSessionBranchPointIds = new List<string>(preSessionBranchPointIds);
            return marker;
        }

        private static ParsekScenario NewScenario()
        {
            return new ParsekScenario
            {
                RewindPoints = new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
        }

        private static void Invoke(ParsekScenario scenario, string method, ConfigNode node)
        {
            MethodInfo mi = typeof(ParsekScenario).GetMethod(
                method, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(mi);
            mi.Invoke(scenario, new object[] { node });
        }

        /// <summary>The loaded save's scenario node, written by the real staging writer.</summary>
        private static ConfigNode SaveNode(Action<ParsekScenario> fill)
        {
            var saved = NewScenario();
            fill?.Invoke(saved);
            var node = new ConfigNode("SCENARIO");
            Invoke(saved, "SaveRewindStagingState", node);
            return node;
        }

        /// <summary>The live (memory) scenario, installed as Instance, standing for an instance whose OnLoad completed.</summary>
        private static ParsekScenario Memory(Action<ParsekScenario> fill)
        {
            var memory = NewScenario();
            fill?.Invoke(memory);
            memory.MarkInSessionStagedStateLoadedForTesting();
            ParsekScenario.SetInstanceForTesting(memory);
            return memory;
        }

        /// <summary>
        /// One OnLoad in production order: the old instance's capture (what OnDestroy calls),
        /// the new instance, <c>LoadRewindStagingState</c>, the two plain-rewind carries, step A,
        /// the tree restore (<paramref name="treeRestore"/>: the detach a resumed tree does),
        /// step B, and the sweep.
        /// </summary>
        private static ParsekScenario Load(ParsekScenario memory, ConfigNode saved, EarlyLoadKind early,
            Action treeRestore = null, bool sweep = false, bool capture = true,
            Action<ParsekScenario> afterStepA = null)
        {
            if (capture && !ReferenceEquals(memory, null))
                memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            var fresh = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(fresh);
            Invoke(fresh, "LoadRewindStagingState", saved);
            RewindCarry.ReinstallRewindCarriedRewindPointsAfterLoad(fresh);
            RewindCarry.ReinstallRewindCarriedStagedListsAfterLoad(fresh);
            fresh.ApplyInSessionStagedStateHandoffStepA(early);
            afterStepA?.Invoke(fresh);
            treeRestore?.Invoke();
            fresh.ApplyInSessionStagedStateHandoffStepB();
            if (sweep)
                LoadTimeSweep.Run();
            EffectiveState.ResetCachesForTesting();
            return fresh;
        }

        private static void AddDeathAction()
        {
            Ledger.AddAction(new GameAction
            {
                ActionId = DeathActionId,
                UT = 58.0,
                Type = GameActionType.ReputationPenalty,
                RecordingId = OriginId,
            });
        }

        private static bool ElsHas(string actionId)
            => EffectiveState.ComputeELS().Any(a => a.ActionId == actionId);

        private static bool ErsHas(string recordingId)
            => EffectiveState.ComputeERS().Any(r => r.RecordingId == recordingId);

        /// <summary>Tree T: origin A and its merged Re-Fly A', both committed, rp_t on its split.</summary>
        private static void InstallMergedReFlyTree()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t" },
                Rec(OriginId, 50.0, MergeState.Immutable),
                Rec(ForkId, 55.0, MergeState.Immutable));
        }

        // =====================================================================
        // F9 into a save from before a Re-Fly merge (design 3.4 case 1)
        // =====================================================================

        [Fact]
        public void Quickload_SaveBeforeReFlyMerge_OriginStaysInvisible()
        {
            InstallMergedReFlyTree();
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId)));
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Equal(new[] { "rel_a" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.False(ErsHas(OriginId), "the re-flown origin must stay superseded after the quickload");
            Assert.True(ErsHas(ForkId));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewind]")
                && l.Contains("In-session staged lists from memory:")
                && l.Contains("supersedes installed=1 loadedFromSave=0 restored=1 staleDropped=0"));
        }

        [Fact]
        public void Quickload_SaveBeforeReFlyMerge_TombstonedDeathStaysOutOfEls()
        {
            InstallMergedReFlyTree();
            AddDeathAction();
            var memory = Memory(s =>
            {
                s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId));
                s.LedgerTombstones.Add(Tomb("tomb_a", DeathActionId, ForkId));
            });
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Equal(new[] { "tomb_a" }, loaded.LedgerTombstones.Select(t => t.TombstoneId));
            Assert.False(ElsHas(DeathActionId), "the retired crew death must stay retired after the quickload");
        }

        [Fact]
        public void Quickload_RowsOnlyInTheSave_AreNotResurrected()
        {
            // Mirror: a row memory already removed (a tree discard after the save) stays removed.
            InstallMergedReFlyTree();
            var memory = Memory(null);
            ConfigNode saved = SaveNode(s =>
            {
                s.RecordingSupersedes.Add(Rel("rel_gone", "rec_deleted_origin", "rec_deleted_fork"));
                s.RecordingRewindRetirements.Add(new RecordingRewindRetirement
                {
                    RetirementId = "rrt_gone",
                    RecordingId = "rec_deleted_fork",
                    RestoredRecordingId = "rec_deleted_origin",
                    Reason = RecordingRewindRetirement.DefaultReason,
                });
            });

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Empty(loaded.RecordingSupersedes);
            Assert.Empty(loaded.RecordingRewindRetirements);
        }

        // =====================================================================
        // Rewind points: owner partition (design 3.3)
        // =====================================================================

        [Fact]
        public void Quickload_CommittedTreeRpCreatedAfterSave_StaysListed()
        {
            InstallCommittedTree(TreeId, new[] { "rp_new" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            var rpNew = Rp("rp_new");
            var memory = Memory(s => s.RewindPoints.Add(rpNew));
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, sweep: true);

            Assert.Same(rpNew, Assert.Single(loaded.RewindPoints));
            Assert.Empty(deletedRpIds);
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewind]")
                && l.Contains("In-session RP owner partition:")
                && l.Contains("committedOwner kept=0 memoryOnlyKept=1 saveOnlyDropped=0"));
        }

        [Fact]
        public void StepB_EitherLinkMakesTheCommittedTreeTheOwner()
        {
            // A point belongs to a committed tree through its own BranchPointId or through the
            // tree's branch point naming it (RewindPointId, the link the commit-time promotion
            // reads); each link alone must keep a memory-only point.
            var tree = BuildTree(TreeId, null, Rec(OriginId, 50.0, MergeState.Immutable));
            tree.BranchPoints.Add(new BranchPoint { Id = "bp_by_id", Type = BranchPointType.JointBreak });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_backref", Type = BranchPointType.JointBreak, RewindPointId = "rp_by_backref",
            });
            RecordingStore.AddRecordingWithTreeForTesting(tree.Recordings[OriginId], TreeId);
            RecordingStore.AddCommittedTreeForTesting(tree);
            var byId = Rp("rp_by_id");
            byId.BranchPointId = "bp_by_id";
            var byBackref = Rp("rp_by_backref");
            byBackref.BranchPointId = "bp_not_in_any_tree";
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(byId);
                s.RewindPoints.Add(byBackref);
            });

            var loaded = Load(memory, SaveNode(null), EarlyLoadKind.InSession);

            Assert.Equal(new[] { "rp_by_id", "rp_by_backref" }, loaded.RewindPoints.Select(r => r.RewindPointId));
        }

        [Fact]
        public void Quickload_RpReapedAfterSave_NotResurrected()
        {
            InstallCommittedTree(TreeId, new[] { "rp_old" }, Rec(OriginId, 50.0, MergeState.Immutable));
            var memory = Memory(null);
            ConfigNode saved = SaveNode(s => s.RewindPoints.Add(Rp("rp_old")));

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Empty(loaded.RewindPoints);
            Assert.Empty(deletedRpIds);
            Assert.Contains(logLines, l => l.Contains("In-session RP owner partition:")
                && l.Contains("saveOnlyDropped=1"));
        }

        [Fact]
        public void Quickload_ResumedTreeRp_FollowsTheSave()
        {
            // The quicksave's own flight (tree R) is committed in memory until the active-tree
            // restore detaches it; its rewind points then follow the save, and a point memory
            // created after the quicksave drops out of the list with its file left on disk.
            InstallCommittedTree("tree_r", new[] { "rp_r_shared", "rp_r_mem_only", "rp_r_save_only" },
                Rec("rec_r", 40.0, MergeState.Immutable, "tree_r"));
            var memShared = Rp("rp_r_shared");
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(memShared);
                s.RewindPoints.Add(Rp("rp_r_mem_only"));
            });
            ConfigNode saved = SaveNode(s =>
            {
                s.RewindPoints.Add(Rp("rp_r_shared", sessionProvisional: true));
                s.RewindPoints.Add(Rp("rp_r_save_only", sessionProvisional: true));
            });

            var loaded = Load(memory, saved, EarlyLoadKind.InSession,
                treeRestore: () => RecordingStore.RemoveCommittedTreeById("tree_r", "test-detach"));

            Assert.Equal(new[] { "rp_r_shared", "rp_r_save_only" }, loaded.RewindPoints.Select(r => r.RewindPointId));
            Assert.NotSame(memShared, loaded.RewindPoints[0]);
            Assert.True(loaded.RewindPoints[0].SessionProvisional, "the loaded instance stands for a resumed flight");
            Assert.Empty(deletedRpIds);
            Assert.Contains(logLines, l => l.Contains("In-session RP owner partition:")
                && l.Contains("followSave kept=2 memoryOnlyDropped=1"));
        }

        [Fact]
        public void StockRevert_RevertedFlightRps_FollowTheSave()
        {
            // A reverted flight's tree is the pending Limbo tree, never committed: its staging
            // rewind points follow the launch-state save (today's behaviour), files untouched.
            var reverted = BuildTree("tree_reverted", new[] { "rp_flight" },
                Rec("rec_flight", 10.0, MergeState.NotCommitted, "tree_reverted"));
            PendingTreeSlot.StashPendingTree(reverted, PendingTreeState.Limbo);
            InstallMergedReFlyTree();
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_flight", sessionProvisional: true));
                s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId));
            });
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, sweep: true);

            Assert.Empty(loaded.RewindPoints);
            Assert.Empty(deletedRpIds);
            Assert.Equal(new[] { "rel_a" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
        }

        // =====================================================================
        // Stock revert: the reverted flight's rewind point file (owner ruling 2026-11-21)
        // =====================================================================

        /// <summary>The reverted flight's state in memory: its tree pending (Limbo, never
        /// committed) and its staging's rewind point in memory's list; the loaded save is the
        /// launch state.</summary>
        private static ParsekScenario RevertedFlightMemory()
        {
            var reverted = BuildTree("tree_reverted", new[] { "rp_flight" },
                Rec("rec_flight", 10.0, MergeState.NotCommitted, "tree_reverted"));
            PendingTreeSlot.StashPendingTree(reverted, PendingTreeState.Limbo);
            return Memory(s => s.RewindPoints.Add(Rp("rp_flight", sessionProvisional: true)));
        }

        private string WriteRewindPointFile(string rpId)
        {
            string dir = Path.Combine(tempSaveRoot, "Parsek", "RewindPoints");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, rpId + ".sfs");
            File.WriteAllText(path, "GAME\n{\n}\n");
            return path;
        }

        private void WriteReferrerNamingPoint(string fileName, string rpId)
        {
            File.WriteAllText(Path.Combine(tempSaveRoot, fileName),
                "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tREWIND_POINTS\n\t\t{\n"
                + "\t\t\tPOINT\n\t\t\t{\n\t\t\t\trewindPointId = " + rpId + "\n\t\t\t}\n\t\t}\n\t}\n}\n");
        }

        [Fact]
        public void StockRevert_RevertedFlightRpFile_DeletedAtOnce()
        {
            UseTempSaveRoot();
            string file = WriteRewindPointFile("rp_flight");
            var memory = RevertedFlightMemory();

            var loaded = Load(memory, SaveNode(null), EarlyLoadKind.InSession);
            int deleted = loaded.DeleteRevertedFlightRewindPointFiles(LoadKind.StockRevert);

            Assert.Empty(loaded.RewindPoints);
            Assert.Equal(1, deleted);
            Assert.False(File.Exists(file), "the reverted flight's rewind point file must go with the revert");
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Rewind point file deleted on revert: rp=rp_flight path=Parsek/RewindPoints/rp_flight.sfs"));
        }

        // catches: the revert pass deleting only <rpId>.sfs, so a compressed point's file (and a
        // crashed compressed write's temp) outlives the revert (design-recorder-format-step.md 8.6.3).
        [Fact]
        public void StockRevert_RevertedFlightCompressedRpFiles_EveryStoredNameDeleted()
        {
            UseTempSaveRoot();
            string plain = WriteRewindPointFile("rp_flight");
            string gz = RewindFileContainer.CompressedPathFor(plain);
            string gzTemp = gz + FileIOUtils.SafeWriteTempSuffix;
            File.Move(plain, gz);
            File.WriteAllText(gzTemp, "partial");
            var memory = RevertedFlightMemory();

            var loaded = Load(memory, SaveNode(null), EarlyLoadKind.InSession);
            int deleted = loaded.DeleteRevertedFlightRewindPointFiles(LoadKind.StockRevert);

            Assert.Equal(1, deleted);
            Assert.False(File.Exists(gz), "the reverted flight's compressed point file must go with the revert");
            Assert.False(File.Exists(gzTemp));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Rewind point file deleted on revert: rp=rp_flight path=Parsek/RewindPoints/rp_flight.sfs.gz"));
        }

        [Theory]
        [InlineData("QuickloadFlight")]
        [InlineData("InSessionOther")]
        [InlineData("DiscardReFly")]
        public void NotARevert_DroppedRpFile_Kept(string kindName)
        {
            // Owner ruling OQ-3 for every other in-session load: the point leaves the list, its
            // file stays for the collector (an F9 may still want it).
            UseTempSaveRoot();
            string file = WriteRewindPointFile("rp_flight");
            var memory = RevertedFlightMemory();

            var loaded = Load(memory, SaveNode(null), EarlyLoadKind.InSession);
            int deleted = loaded.DeleteRevertedFlightRewindPointFiles(
                (LoadKind)Enum.Parse(typeof(LoadKind), kindName));

            Assert.Empty(loaded.RewindPoints);
            Assert.Equal(0, deleted);
            Assert.True(File.Exists(file));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind point file deleted on revert"));
        }

        [Fact]
        public void StockRevert_RpAQuicksaveStillNames_FileKept()
        {
            // A mid-flight F5 after the staging names the point: an F9 to it after the revert
            // needs the file (the OQ-3 case), so the revert keeps it.
            UseTempSaveRoot();
            string file = WriteRewindPointFile("rp_flight");
            WriteReferrerNamingPoint("quicksave.sfs", "rp_flight");
            var memory = RevertedFlightMemory();

            var loaded = Load(memory, SaveNode(null), EarlyLoadKind.InSession);
            int deleted = loaded.DeleteRevertedFlightRewindPointFiles(LoadKind.StockRevert);

            Assert.Equal(0, deleted);
            Assert.True(File.Exists(file));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Rewind point file kept on revert: rp=rp_flight reason=named-by-save"));
        }

        [Fact]
        public void StockRevert_PointTheLoadedSaveLists_FileKept()
        {
            // The reverted-to save lists the point: it follows the save, is not dropped, and its
            // file is untouched.
            UseTempSaveRoot();
            string file = WriteRewindPointFile("rp_flight");
            var memory = RevertedFlightMemory();

            var loaded = Load(memory, SaveNode(s => s.RewindPoints.Add(Rp("rp_flight", sessionProvisional: true))),
                EarlyLoadKind.InSession);
            int deleted = loaded.DeleteRevertedFlightRewindPointFiles(LoadKind.StockRevert);

            Assert.Equal(new[] { "rp_flight" }, loaded.RewindPoints.Select(r => r.RewindPointId));
            Assert.Equal(0, deleted);
            Assert.True(File.Exists(file));
        }

        [Fact]
        public void SelectRevertDroppedRewindPointFileIds_OnlyStockRevert_NeverAnInstalledPoint()
        {
            var dropped = new List<string> { "rp_a", "rp_b", "rp_a", "", null };
            var installed = new List<RewindPoint> { new RewindPoint { RewindPointId = "rp_b" } };

            Assert.Equal(new[] { "rp_a" },
                InSessionStagedStateHandoff.SelectRevertDroppedRewindPointFileIds(LoadKind.StockRevert, dropped, installed));
            foreach (LoadKind kind in Enum.GetValues(typeof(LoadKind)))
            {
                if (kind == LoadKind.StockRevert) continue;
                Assert.Empty(InSessionStagedStateHandoff.SelectRevertDroppedRewindPointFileIds(kind, dropped, installed));
            }
            Assert.Empty(InSessionStagedStateHandoff.SelectRevertDroppedRewindPointFileIds(LoadKind.StockRevert, null, installed));
        }

        [Fact]
        public void MergeRewindPointsByOwner_ReportsTheDroppedMemoryOnlyIds()
        {
            var memory = new List<RewindPoint>
            {
                new RewindPoint { RewindPointId = "rp_drop" },
                new RewindPoint { RewindPointId = "rp_both" },
                new RewindPoint { RewindPointId = "rp_committed", BranchPointId = "bp_c" },
            };
            var loaded = new List<RewindPoint> { new RewindPoint { RewindPointId = "rp_both" } };
            var dropped = new List<string>();

            var result = InSessionStagedStateHandoff.MergeRewindPointsByOwner(memory, loaded,
                rp => rp.BranchPointId == "bp_c", out RewindPointPartitionCounts counts, null, dropped);

            Assert.Equal(new[] { "rp_both", "rp_committed" }, result.Select(r => r.RewindPointId));
            Assert.Equal(new[] { "rp_drop" }, dropped);
            Assert.Equal(1, counts.FollowSaveMemoryOnlyDropped);
        }

        // =====================================================================
        // Re-Fly sessions (design 3.4 cases 2-4)
        // =====================================================================

        [Fact]
        public void Quickload_SaveBeforeSessionStarted_SessionRpsPurgedWithFiles()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            var provisional = Rec("rec_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = SessionS;
            RecordingStore.AddProvisional(provisional);
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RewindPoints.Add(Rp("rp_s_child", sessionProvisional: true, creatingSessionId: SessionS));
                s.ActiveReFlySessionMarker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            });
            ConfigNode saved = SaveNode(s => s.RewindPoints.Add(Rp("rp_t")));

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, sweep: true);

            Assert.Null(loaded.ActiveReFlySessionMarker);
            Assert.Equal(new[] { "rp_t" }, loaded.RewindPoints.Select(r => r.RewindPointId));
            Assert.Equal(new[] { "rp_s_child" }, deletedRpIds);
            Assert.Contains(logLines, l => l.Contains("Purged session-prov rp=rp_s_child"));
        }

        [Fact]
        public void Quickload_SameInstantDuringSession_NoChange()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            InstallCommittedTree("tree_x", null,
                Rec("rec_x_origin", 20.0, MergeState.Immutable, "tree_x"),
                Rec("rec_x_fork", 25.0, MergeState.Immutable, "tree_x"));
            var provisional = Rec("rec_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = SessionS;
            RecordingStore.AddProvisional(provisional);
            Action<ParsekScenario> state = s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RewindPoints.Add(Rp("rp_s_child", sessionProvisional: true, creatingSessionId: SessionS));
                s.RecordingSupersedes.Add(Rel("rel_other", "rec_x_origin", "rec_x_fork"));
                s.ActiveReFlySessionMarker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            };
            var memory = Memory(state);
            ConfigNode saved = SaveNode(state);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, sweep: true);

            Assert.NotNull(loaded.ActiveReFlySessionMarker);
            Assert.Equal(SessionS, loaded.ActiveReFlySessionMarker.SessionId);
            Assert.Equal(new[] { "rp_t", "rp_s_child" }, loaded.RewindPoints.Select(r => r.RewindPointId));
            Assert.Equal(new[] { "rel_other" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Empty(deletedRpIds);
        }

        /// <summary>
        /// Owner ruling OQ-1, first half: F9 into a quicksave taken during a Re-Fly session that
        /// has since merged resumes that session. Memory holds the merge (A->A' row, A's death
        /// tombstoned, the session's rewind point promoted); the restore detaches the committed
        /// tree and stashes the save's copy, whose A' is the session's NotCommitted provisional.
        /// The rows stay (from memory), the save's marker validates against the pending tree, and
        /// the session's rewind point comes back session-scoped from the save.
        /// </summary>
        [Fact]
        public void Quickload_SaveDuringMergedSession_ResumesSession_RowsKept()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t", "rp_s_child" },
                Rec(OriginId, 50.0, MergeState.Immutable),
                Rec(ForkId, 55.0, MergeState.Immutable));
            AddDeathAction();
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RewindPoints.Add(Rp("rp_s_child"));
                s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId));
                s.LedgerTombstones.Add(Tomb("tomb_a", DeathActionId, ForkId));
            });
            ConfigNode saved = SaveNode(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RewindPoints.Add(Rp("rp_s_child", sessionProvisional: true, creatingSessionId: SessionS));
                s.ActiveReFlySessionMarker = Marker(SessionS, ForkId, OriginId, "rp_t");
            });

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, sweep: true,
                treeRestore: () =>
                {
                    RecordingStore.RemoveCommittedTreeById(TreeId, "test-detach");
                    var resumed = BuildTree(TreeId, new[] { "rp_t", "rp_s_child" },
                        Rec(OriginId, 50.0, MergeState.Immutable),
                        Rec(ForkId, 55.0, MergeState.NotCommitted));
                    PendingTreeSlot.StashPendingTree(resumed, PendingTreeState.Limbo);
                });

            Assert.NotNull(loaded.ActiveReFlySessionMarker);
            Assert.Equal(SessionS, loaded.ActiveReFlySessionMarker.SessionId);
            Assert.Contains(logLines, l => l.Contains("Marker valid sess=" + SessionS));
            Assert.Equal(new[] { "rel_a" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Equal(new[] { "tomb_a" }, loaded.LedgerTombstones.Select(t => t.TombstoneId));
            var sessionRp = loaded.RewindPoints.Single(r => r.RewindPointId == "rp_s_child");
            Assert.True(sessionRp.SessionProvisional);
            Assert.Equal(SessionS, sessionRp.CreatingSessionId);
            Assert.Empty(deletedRpIds);
        }

        // =====================================================================
        // An in-session load of a save of a flight committed and re-flown since: the restore
        // (ParsekScenario.TryRestoreActiveTreeNode) detaches the committed copy and stashes the
        // save's tree; every row stays memory's.
        // =====================================================================

        private const string CoreId = "rec_core";
        private const string SecondChildId = "rec_c";
        private const string SecondForkId = "rec_c_prime";
        private const double NamedSaveUT = 200.0;

        private void UseTempSaveRoot()
        {
            tempSaveRoot = Path.Combine(Path.GetTempPath(), "parsek-insession-rows-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSaveRoot);
            RecordingPaths.SaveRootOverrideForTesting = tempSaveRoot;
        }

        private static Recording Flown(string id, uint pid, int epoch, MergeState state, params double[] uts)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = TreeId,
                VesselName = id,
                VesselPersistentId = pid,
                MergeState = state,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = epoch,
            };
            foreach (double ut in uts)
            {
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut, altitude = 1000.0, bodyName = "Kerbin",
                    rotation = UnityEngine.Quaternion.identity, velocity = UnityEngine.Vector3.zero,
                });
            }
            rec.ExplicitStartUT = uts[0];
            rec.ExplicitEndUT = uts[uts.Length - 1];
            return rec;
        }

        /// <summary>
        /// Tree T as memory holds it now: the core stage, the booster O that crashed at 300 and
        /// its merged Re-Fly A', plus <paramref name="extra"/>; every member's sidecars written
        /// at epoch 2 by the OnSaves since the named save, so the save's epoch-1 members read
        /// stale and the restore salvages them from this copy.
        /// </summary>
        private static RecordingTree InstallCommittedFlownTree(params Recording[] extra)
        {
            var recs = new List<Recording>
            {
                Flown(CoreId, 111u, 2, MergeState.Immutable, 100.0, 150.0, 320.0),
                Flown(OriginId, 222u, 2, MergeState.Immutable, 120.0, 180.0, 300.0),
                Flown(ForkId, 223u, 2, MergeState.Immutable, 120.0, 200.0, 310.0),
            };
            recs.AddRange(extra);
            var tree = InstallCommittedTree(TreeId, new[] { "rp_t" }, recs.ToArray());
            tree.RootRecordingId = CoreId;
            tree.Recordings[OriginId].TerminalStateValue = TerminalState.Destroyed;
            foreach (var rec in tree.Recordings.Values)
                WriteSidecars(rec, 2);
            return tree;
        }

        private static void WriteSidecars(Recording rec, int epoch)
        {
            var onDisk = Recording.DeepClone(rec);
            onDisk.SidecarEpoch = epoch - 1;
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                onDisk,
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(onDisk.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(onDisk.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(onDisk.RecordingId)),
                incrementEpoch: true));
            Assert.Equal(epoch, onDisk.SidecarEpoch);
        }

        /// <summary>The named save's own copy of T, still flying at 200: the active tree node.</summary>
        private static RecordingTree AddSavedActiveTree(ConfigNode saved, params Recording[] extra)
            => AddSavedActiveTreeShaped(saved, null, extra);

        /// <summary><see cref="AddSavedActiveTree"/> with <paramref name="shape"/> applied before the node is written.</summary>
        private static RecordingTree AddSavedActiveTreeShaped(ConfigNode saved, Action<RecordingTree> shape,
            params Recording[] extra)
        {
            var recs = new List<Recording>
            {
                Flown(CoreId, 111u, 1, MergeState.NotCommitted, 100.0, 150.0, NamedSaveUT),
                Flown(OriginId, 222u, 1, MergeState.NotCommitted, 120.0, 180.0, NamedSaveUT),
            };
            recs.AddRange(extra);
            var tree = BuildTree(TreeId, new[] { "rp_t" }, recs.ToArray());
            tree.RootRecordingId = CoreId;
            tree.ActiveRecordingId = CoreId;
            shape?.Invoke(tree);
            tree.RebuildBackgroundMap();
            var treeNode = saved.AddNode("RECORDING_TREE");
            tree.Save(treeNode);
            treeNode.AddValue("isActive", "True");
            return tree;
        }

        /// <summary>One split: <paramref name="parentId"/> -> <paramref name="childIds"/> through <paramref name="bpId"/>.</summary>
        private static void LinkSplit(RecordingTree tree, string bpId, string parentId, params string[] childIds)
        {
            BranchPoint bp = tree.BranchPoints.FirstOrDefault(b => b.Id == bpId);
            if (bp == null)
            {
                bp = new BranchPoint { Id = bpId, Type = BranchPointType.JointBreak };
                tree.BranchPoints.Add(bp);
            }
            bp.ParentRecordingIds = new List<string> { parentId };
            bp.ChildRecordingIds = new List<string>(childIds);
            tree.Recordings[parentId].ChildBranchPointId = bpId;
            foreach (string childId in childIds)
                tree.Recordings[childId].ParentBranchPointId = bpId;
        }

        private const string SessionS2 = "sess_s2";

        /// <summary>A Re-Fly provisional as <c>RewindInvoker.BuildProvisionalRecording</c> stamps it.</summary>
        private static Recording Provisional(Recording rec, string sessionId, string rpId, string supersedeTargetId)
        {
            rec.CreatingSessionId = sessionId;
            rec.ProvisionalForRpId = rpId;
            rec.SupersedeTargetId = supersedeTargetId;
            return rec;
        }

        /// <summary>
        /// A load that does not land in FLIGHT detaches the committed copy and stashes the save's
        /// tree with A' spliced in: the rows stay from memory, so O stays replaced by the A' the
        /// outside-flight commit keeps.
        /// </summary>
        [Fact]
        public void LoadOutsideFlight_DetachWithoutResume_RowsStayFromMemory()
        {
            UseTempSaveRoot();
            RecordingTree committed = InstallCommittedFlownTree();
            Provisional(committed.Recordings[ForkId], SessionS, "rp_t", OriginId);
            AddDeathAction();
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId));
                s.LedgerTombstones.Add(Tomb("tomb_a", DeathActionId, ForkId));
            });
            ConfigNode saved = SaveNode(s => s.RewindPoints.Add(Rp("rp_t")));
            RecordingTree savedTree = AddSavedActiveTree(saved);
            foreach (var rec in savedTree.Recordings.Values)
                WriteSidecars(rec, 1);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, treeRestore: () =>
                Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved, EarlyLoadKind.InSession, false)));

            Assert.DoesNotContain(logLines, l => l.Contains("Quickload committed-copy restore"));
            Assert.DoesNotContain(RecordingStore.CommittedTrees, t => t.Id == TreeId);
            Assert.True(PendingTreeSlot.PendingTree.Recordings.ContainsKey(ForkId));
            Assert.Equal(new[] { "rel_a" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Equal(new[] { "tomb_a" }, loaded.LedgerTombstones.Select(t => t.TombstoneId));
        }

        // =====================================================================
        // Discard Re-fly (design 3.4 case 6; DISCARD-REFLY-PRELAUNCH-PURGES-NESTED-ORIGIN-RP)
        // =====================================================================

        private void WireDiscardSeams()
        {
            RevertInterceptor.DiscardReFlyLoadGameForTesting = (rp, name) => { };
            RevertInterceptor.DiscardReFlyLoadSceneForTesting = (scene, facility) => { };
            RevertInterceptor.DiscardReFlyQuicksaveExistsForTesting = _ => true;
            RevertInterceptor.ScreenMessagePostForTesting = _ => { };
        }

        /// <summary>
        /// The Discard Re-fly load lands on ONE OnLoad: the Space Center's (Launch) or the
        /// editor's (Prelaunch) scene start reloads persistent.sfs (decompiled
        /// SpaceCenterMain.Start / EditorDriver.Start), which the handler writes from the
        /// rewind-point game it loaded. Whatever that node carries, the handoff the old instance captured after the
        /// handler mutated memory supplies the marker, the journal, the rows and the committed
        /// tree's rewind points.
        /// </summary>
        private ParsekScenario DiscardThenLoad(RevertTarget target, ConfigNode saved, ParsekScenario memory)
        {
            WireDiscardSeams();
            RevertInterceptor.DiscardReFlyHandler(memory.ActiveReFlySessionMarker, target, EditorFacility.VAB);
            Assert.Null(memory.ActiveReFlySessionMarker);
            GameScenes scene = DiscardReFlyLoadIntent.ExpectedSceneFor(target);
            HighLogic.LoadedScene = scene;
            bool discard = DiscardReFlyLoadIntent.TryConsume(scene, "test", out _, out _);
            Assert.True(discard);
            EarlyLoadKind early = LoadReconcilePolicy.ClassifyEarly(true, false, false, discard, false, false);
            Assert.Equal(EarlyLoadKind.DiscardReFly, early);
            return Load(memory, saved, early, sweep: true);
        }

        [Fact]
        public void DiscardReFly_PromotedOriginRpAndNullMarker_SurviveTheLoad()
        {
            // The origin RP carries the session's stamp (the invariant violation the handler
            // defends against by always clearing CreatingSessionId); the node the load reads
            // still has it stamped and the session's marker live.
            InstallCommittedTree(TreeId, new[] { "rp_origin" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            var provisional = Rec("rec_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = SessionS;
            RecordingStore.AddProvisional(provisional);
            var marker = Marker(SessionS, "rec_provisional", OriginId, "rp_origin");
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_origin", sessionProvisional: true, creatingSessionId: SessionS));
                s.ActiveReFlySessionMarker = marker;
            });
            ConfigNode saved = SaveNode(s =>
            {
                s.RewindPoints.Add(Rp("rp_origin", sessionProvisional: true, creatingSessionId: SessionS));
                s.ActiveReFlySessionMarker = Marker(SessionS, "rec_provisional", OriginId, "rp_origin");
                s.ActiveMergeJournal = new MergeJournal { JournalId = "mj_stale", SessionId = SessionS, Phase = MergeJournal.Phases.Begin };
            });

            var loaded = DiscardThenLoad(RevertTarget.Launch, saved, memory);

            Assert.Null(loaded.ActiveReFlySessionMarker);
            Assert.Null(loaded.ActiveMergeJournal);
            var origin = Assert.Single(loaded.RewindPoints);
            Assert.Equal("rp_origin", origin.RewindPointId);
            Assert.False(origin.SessionProvisional);
            Assert.Null(origin.CreatingSessionId);
            Assert.Empty(deletedRpIds);
            Assert.Contains(logLines, l => l.Contains("In-session staged lists from memory:")
                && l.Contains("marker source=memory"));
        }

        [Fact]
        public void DiscardReFlyPrelaunch_NestedOriginRp_NotPurged()
        {
            // rp_nested was authored inside session S0, which merged (its point promoted in
            // memory); the node the editor load reads carries S0's stale marker and the point
            // still stamped S0. S1 re-flies rp_nested and is discarded to the editor.
            InstallCommittedTree(TreeId, new[] { "rp_nested" },
                Rec(OriginId, 50.0, MergeState.CommittedProvisional),
                Rec("rec_s0_fork", 52.0, MergeState.Immutable));
            var provisional = Rec("rec_s1_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = "sess_s1";
            RecordingStore.AddProvisional(provisional);
            var memory = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_nested"));
                s.ActiveReFlySessionMarker = Marker("sess_s1", "rec_s1_provisional", OriginId, "rp_nested");
            });
            ConfigNode saved = SaveNode(s =>
            {
                s.RewindPoints.Add(Rp("rp_nested", sessionProvisional: true, creatingSessionId: "sess_s0"));
                s.ActiveReFlySessionMarker = Marker("sess_s0", "rec_s0_fork", OriginId, "rp_nested");
            });

            var loaded = DiscardThenLoad(RevertTarget.Prelaunch, saved, memory);

            Assert.Null(loaded.ActiveReFlySessionMarker);
            var nested = Assert.Single(loaded.RewindPoints);
            Assert.Equal("rp_nested", nested.RewindPointId);
            Assert.False(nested.SessionProvisional);
            Assert.Empty(deletedRpIds);
            Assert.DoesNotContain(logLines, l => l.Contains("Purged session-prov rp=rp_nested"));
        }

        // =====================================================================
        // Discard of a session whose tree no committed copy backs
        // =====================================================================

        /// <summary>
        /// Tree T detached into the pending slot (no committed copy under its id) with the
        /// session's provisional A' (NotCommitted) and the origin A, an unrelated committed tree
        /// whose rows must stay, and the session's live marker. Phase 3 of the load design deleted
        /// the prune of rows a resumed merged attempt's first merge wrote, so the fixture carries
        /// no row naming A'.
        /// </summary>
        private const string EarlierChildId = "rec_d";
        private const string EarlierForkId = "rec_d0";
        private const string EarlierDeathActionId = "act_d_death";

        private (ParsekScenario Scenario, RecordingTree Tree, ReFlySessionMarker Marker) BuildDetachedSession(
            bool withEarlierSameRpAttempt = false)
        {
            InstallCommittedTree("tree_x", null,
                Rec("rec_x_origin", 20.0, MergeState.Immutable, "tree_x"),
                Rec("rec_x_fork", 25.0, MergeState.Immutable, "tree_x"));
            var fork = Provisional(Rec(ForkId, 55.0, MergeState.NotCommitted), SessionS, "rp_t", OriginId);
            var members = new List<Recording> { Rec(OriginId, 50.0, MergeState.Immutable), fork };
            if (withEarlierSameRpAttempt)
            {
                // Session S0 re-flew rp_t's other slot (D) and merged BEFORE S started, so before the
                // save too: committed history, still carrying S0's stamps (a merge clears neither).
                members.Add(Rec(EarlierChildId, 50.0, MergeState.Immutable));
                members.Add(Provisional(Rec(EarlierForkId, 52.0, MergeState.Immutable), "sess_s0", "rp_t", EarlierChildId));
            }
            var tree = BuildTree(TreeId, new[] { "rp_t" }, members.ToArray());
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            if (withEarlierSameRpAttempt)
            {
                Ledger.AddAction(new GameAction
                {
                    ActionId = EarlierDeathActionId,
                    UT = 51.0,
                    Type = GameActionType.ReputationPenalty,
                    RecordingId = EarlierChildId,
                });
            }
            AddDeathAction();
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_x_penalty",
                UT = 22.0,
                Type = GameActionType.ReputationPenalty,
                RecordingId = "rec_x_origin",
            });
            // As AtomicMarkerWrite writes it: the branch points T held when S started.
            var marker = ProductionMarker(SessionS, ForkId, OriginId, "rp_t", BpFor("rp_t"));
            var scenario = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RecordingSupersedes.Add(Rel("rel_x", "rec_x_origin", "rec_x_fork"));
                s.LedgerTombstones.Add(Tomb("tomb_x", "act_x_penalty", "rec_x_fork"));
                if (withEarlierSameRpAttempt)
                {
                    s.RecordingSupersedes.Add(Rel("rel_d", EarlierChildId, EarlierForkId));
                    s.LedgerTombstones.Add(Tomb("tomb_d", EarlierDeathActionId, EarlierForkId));
                }
                s.ActiveReFlySessionMarker = marker;
            });
            EffectiveState.ResetCachesForTesting();
            return (scenario, tree, marker);
        }

        /// <summary>
        /// ESC-DISCARD-REFLY-AFTER-A-QUICKLOAD-MAY-LOSE-THE-TREE: an F9 during a Re-Fly detaches
        /// every committed copy of the session's tree (TryRestoreActiveTreeNode), so the resumed
        /// tree is the only instance left. The Esc-menu Discard Re-fly must put it back committed,
        /// sanitized, as the merge-dialog Discard does; the scene exit it arms drops the live
        /// reference without a commit, so without the restore the whole flight, origin included,
        /// leaves the timeline.
        /// </summary>
        [Fact]
        public void DiscardOfDetachedSession_EscMenu_OriginBackInTheTimeline()
        {
            var resumed = BuildDetachedSession();
            Assert.DoesNotContain(RecordingStore.CommittedTrees, t => t.Id == TreeId);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(resumed.Marker, RevertTarget.Launch, EditorFacility.VAB);

            var committed = Assert.Single(RecordingStore.CommittedTrees, t => t.Id == TreeId);
            Assert.True(committed.Recordings.ContainsKey(OriginId), "the origin is committed again");
            Assert.False(committed.Recordings.ContainsKey(ForkId), "the discarded attempt is not");
            Assert.Equal(OriginId, committed.ActiveRecordingId);
            Assert.False(PendingTreeSlot.HasPendingTree, "the restored tree does not also stay pending");
            Assert.True(ErsHas(OriginId), "the sanitized tree is committed again with its origin visible");
            Assert.False(ErsHas(ForkId));
            Assert.Contains(logLines, l => l.Contains("[INFO][MergeDialog]")
                && l.Contains("RestoreSanitizedPendingTreeIfDetached: restored committed tree")
                && l.Contains("tree=" + TreeId));
        }

        /// <summary>
        /// The ordinary Esc discard (no quickload): the committed original is still in memory,
        /// so nothing is restored and the live clone is left to the scene exit's drop.
        /// </summary>
        [Fact]
        public void DiscardOfFreshSession_EscMenu_CommittedOriginalPresent_RestoresNothing()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            var provisional = Rec("rec_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = SessionS;
            RecordingStore.AddProvisional(provisional);
            var marker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.ActiveReFlySessionMarker = marker;
            });
            var before = RecordingStore.CommittedTrees.Single(t => t.Id == TreeId);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch, EditorFacility.VAB);

            Assert.Same(before, Assert.Single(RecordingStore.CommittedTrees, t => t.Id == TreeId));
            Assert.DoesNotContain(logLines, l => l.Contains("RestoreSanitizedPendingTreeIfDetached: restored committed tree"));
        }

        [Fact]
        public void DiscardOfDetachedSession_MergeDialog_OriginBackInTheTimeline()
        {
            var resumed = BuildDetachedSession();

            MergeDialog.MergeDiscard(resumed.Tree);

            Assert.Null(resumed.Scenario.ActiveReFlySessionMarker);
            Assert.Equal(new[] { "rel_x" }, resumed.Scenario.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Equal(new[] { "tomb_x" }, resumed.Scenario.LedgerTombstones.Select(t => t.TombstoneId));
            Assert.Contains(RecordingStore.CommittedTrees, t => t.Id == TreeId);
            Assert.True(ErsHas(OriginId), "the sanitized tree is committed again with its origin visible");
            Assert.False(ErsHas(ForkId));
        }

        /// <summary>
        /// Owner ruling D2 on the discard path: an attempt on the same rewind point that merged
        /// BEFORE the resumed session started (S0 on rp_t's other slot) is committed history. A
        /// discard of the resumed session S identifies S's attempt by its session stamp, so S0's
        /// fork, its stamps, its row and its tombstone all survive. The same holds for a live,
        /// never-resumed session: its tree has the same shape (the Re-Fly start splices S0's fork in).
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DiscardOfDetachedSession_EarlierSameRpAttemptMergedBeforeTheSave_Survives(bool mergeDialog)
        {
            var resumed = BuildDetachedSession(withEarlierSameRpAttempt: true);
            Recording earlierFork = resumed.Tree.Recordings[EarlierForkId];

            if (mergeDialog)
            {
                MergeDialog.MergeDiscard(resumed.Tree);
            }
            else
            {
                WireDiscardSeams();
                RevertInterceptor.DiscardReFlyHandler(resumed.Marker, RevertTarget.Launch, EditorFacility.VAB);
            }

            Assert.Null(resumed.Scenario.ActiveReFlySessionMarker);
            Assert.Equal(new[] { "rel_x", "rel_d" }, resumed.Scenario.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Equal(new[] { "tomb_x", "tomb_d" }, resumed.Scenario.LedgerTombstones.Select(t => t.TombstoneId));
            Assert.False(ElsHas(EarlierDeathActionId), "the earlier attempt's retired death stays retired");
            Assert.Equal("sess_s0", earlierFork.CreatingSessionId);
            Assert.Equal("rp_t", earlierFork.ProvisionalForRpId);
            if (mergeDialog)
            {
                var committed = RecordingStore.CommittedTrees.Single(t => t.Id == TreeId);
                Assert.True(committed.Recordings.ContainsKey(EarlierForkId), "the earlier attempt's fork stays committed");
                Assert.False(committed.Recordings.ContainsKey(ForkId));
                Assert.True(ErsHas(EarlierForkId));
                Assert.False(ErsHas(EarlierChildId), "the earlier attempt still supersedes its origin");
            }
            else
            {
                Assert.True(resumed.Tree.Recordings.ContainsKey(EarlierForkId), "the earlier attempt's fork stays in the tree");
            }
        }

        // =====================================================================
        // Retry: the attempt's ledger rows go, nothing else is repaired
        // =====================================================================

        /// <summary>
        /// The ordinary Retry (no quickload): the committed original is still in memory and no row
        /// names the attempt, so the Retry restores nothing and prunes nothing.
        /// </summary>
        [Fact]
        public void RetryOfFreshSession_CommittedOriginalPresent_RestoresNothingAndPrunesNothing()
        {
            InstallCommittedTree("tree_x", null,
                Rec("rec_x_origin", 20.0, MergeState.Immutable, "tree_x"),
                Rec("rec_x_fork", 25.0, MergeState.Immutable, "tree_x"));
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.Immutable));
            var provisional = Provisional(Rec("rec_provisional", 55.0, MergeState.NotCommitted), SessionS, "rp_t", OriginId);
            RecordingStore.AddProvisional(provisional);
            var marker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            var scenario = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RecordingSupersedes.Add(Rel("rel_x", "rec_x_origin", "rec_x_fork"));
                s.ActiveReFlySessionMarker = marker;
            });
            var before = RecordingStore.CommittedTrees.Single(t => t.Id == TreeId);
            bool invoked = false;
            RevertInterceptor.RewindInvokeStartForTesting = (rp, slot) => invoked = true;

            RevertInterceptor.RetryHandler(marker, RevertTarget.Launch);

            Assert.True(invoked);
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Same(before, Assert.Single(RecordingStore.CommittedTrees, t => t.Id == TreeId));
            Assert.Equal(new[] { "rel_x" }, scenario.RecordingSupersedes.Select(r => r.RelationId));
            Assert.DoesNotContain(logLines, l => l.Contains("RestoreSanitizedPendingTreeIfDetached: restored committed tree"));
            Assert.Contains(logLines, l => l.Contains("RepairSessionBeforeRetry callSite=RetryHandler")
                && l.Contains("treeState=still-committed") && l.Contains("stagedRowsPruned=0")
                && l.Contains("restoredCommittedTree=false"));
        }

        // =====================================================================
        // Rewind design section 2.12 Rule 3: Discard and Retry restore the ledger exactly
        // =====================================================================

        private static List<string> LedgerFingerprint()
            => Ledger.Actions
                .Where(a => !RecalculationEngine.IsSeedType(a.Type))
                .Select(a => a.ActionId + "|" + a.Type + "|" + (a.RecordingId ?? "")
                    + "|" + a.FundsAwarded.ToString("R", CultureInfo.InvariantCulture)
                    + "|" + a.ScienceAwarded.ToString("R", CultureInfo.InvariantCulture)
                    + "|" + a.Cost.ToString("R", CultureInfo.InvariantCulture))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();

        private static void AddAttemptRows(string attemptId)
        {
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_attempt_funds", UT = 56.0, Type = GameActionType.FundsEarning,
                FundsAwarded = 1200f, RecordingId = attemptId,
            });
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_attempt_science", UT = 57.0, Type = GameActionType.ScienceEarning,
                ScienceAwarded = 30f, RecordingId = attemptId,
            });
        }

        [Theory]
        [InlineData("esc-menu")]
        [InlineData("merge-dialog")]
        [InlineData("rewind-end")]
        public void DiscardOfDetachedSession_LeavesTheLedgerAsItWasBeforeTheInvocation(string path)
        {
            var resumed = BuildDetachedSession();
            var preInvoke = LedgerFingerprint();
            AddAttemptRows(ForkId);

            if (path == "esc-menu")
            {
                WireDiscardSeams();
                RevertInterceptor.DiscardReFlyHandler(resumed.Marker, RevertTarget.Launch, EditorFacility.VAB);
            }
            else if (path == "merge-dialog")
            {
                MergeDialog.MergeDiscard(resumed.Tree);
            }
            else
            {
                Assert.True(MergeDialog.TryDiscardLiveReFlySessionForRewind(null, "Rewind", out _, out _));
            }
            EffectiveState.ResetCachesForTesting();

            Assert.Null(resumed.Scenario.ActiveReFlySessionMarker);
            Assert.Equal(preInvoke, LedgerFingerprint());
            Assert.True(ElsHas(DeathActionId), "the replaced flight's crew death counts again, as in L");
            Assert.Contains(logLines, l => l.Contains("[INFO][Ledger]")
                && l.Contains("RemoveActionsForRecordings: removed=2"));
            Assert.DoesNotContain(logLines, l => l.Contains("ClearRecordingTagForRecordings"));
        }

        [Fact]
        public void RetryOfDetachedSession_ReinvokeInheritsNoAttemptRow()
        {
            var resumed = BuildDetachedSession();
            var preInvoke = LedgerFingerprint();
            AddAttemptRows(ForkId);
            List<string> atReinvoke = null;
            RevertInterceptor.RewindInvokeStartForTesting = (rp, slot) => atReinvoke = LedgerFingerprint();

            RevertInterceptor.RetryHandler(resumed.Marker, RevertTarget.Launch);

            Assert.Equal(preInvoke, atReinvoke);
            Assert.Contains(logLines, l => l.Contains("[INFO][MergeDialog]")
                && l.Contains("RepairSessionBeforeRetry callSite=RetryHandler")
                && l.Contains("ledgerRowsRemoved=2"));
        }

        [Fact]
        public void RetryOfFreshSession_ReinvokeInheritsNoAttemptRow()
        {
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.Immutable));
            var provisional = Provisional(Rec("rec_provisional", 55.0, MergeState.NotCommitted), SessionS, "rp_t", OriginId);
            RecordingStore.AddProvisional(provisional);
            var marker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.ActiveReFlySessionMarker = marker;
            });
            AddDeathAction();
            var preInvoke = LedgerFingerprint();
            AddAttemptRows("rec_provisional");
            List<string> atReinvoke = null;
            RevertInterceptor.RewindInvokeStartForTesting = (rp, slot) => atReinvoke = LedgerFingerprint();

            RevertInterceptor.RetryHandler(marker, RevertTarget.Launch);

            Assert.Equal(preInvoke, atReinvoke);
            Assert.Contains(logLines, l => l.Contains("RepairSessionBeforeRetry callSite=RetryHandler")
                && l.Contains("ledgerRowsRemoved=2"));
        }

        [Theory]
        [InlineData(SessionS, SessionS, "rp_t", true)]
        [InlineData(SessionS, "sess_other", "rp_t", false)]
        [InlineData(SessionS, null, "rp_t", false)]
        [InlineData(SessionS, SessionS, "rp_other", true)]
        [InlineData(null, null, "rp_t", true)]
        [InlineData(null, null, "rp_other", false)]
        [InlineData(null, "sess_other", "rp_t", false)]
        public void IsCreatedByReFlySession_Pure(string markerSession, string recSession, string recRp, bool expected)
        {
            var marker = Marker(markerSession, ForkId, OriginId, "rp_t");
            var rec = Rec("rec_probe", 10.0, MergeState.Immutable);
            rec.CreatingSessionId = recSession;
            rec.ProvisionalForRpId = recRp;
            Assert.Equal(expected, MergeDialog.IsCreatedByReFlySession(rec, marker));
        }

        /// <summary>
        /// The attempt's branch-point walk with a production marker (pre-session list set): every
        /// split outside the pre-session list is the session's, except that a child stamped by
        /// another session is never adopted.
        /// </summary>
        [Fact]
        public void CollectReFlyAttemptOwnedRecordingIds_BranchPointWalk()
        {
            var fork = Provisional(Rec("a_prime", 100.0, MergeState.NotCommitted), SessionS, "rp_t", "a");
            var otherFork = Provisional(Rec("x2", 100.0, MergeState.Immutable), SessionS2, "rp_s", "x");
            var tree = BuildTree(TreeId, null, Rec("core", 100.0, MergeState.Immutable), Rec("a", 100.0, MergeState.Immutable),
                fork, Rec("p", 100.0, MergeState.Immutable), Rec("x", 100.0, MergeState.Immutable), otherFork,
                Rec("d", 100.0, MergeState.Immutable), Rec("y", 100.0, MergeState.Immutable),
                Rec("z", 100.0, MergeState.Immutable));
            LinkSplit(tree, "bp_x", "x", "y");
            LinkSplit(tree, "bp_pre", "core", "p");
            LinkSplit(tree, "bp_s", "a_prime", "x", "x2");
            LinkSplit(tree, "bp_d", "x2", "d");
            LinkSplit(tree, "bp_late", "core", "z");
            var marker = ProductionMarker(SessionS, "a_prime", "a", "rp_t", "bp_pre");

            var live = MergeDialog.CollectReFlyAttemptOwnedRecordingIds(tree, marker);
            Assert.Equal(new[] { "a_prime", "d", "x", "y", "z" }, live.OrderBy(x => x, StringComparer.Ordinal));
            Assert.Contains(logLines, l => l.Contains("AddSessionBranchPointDescendantAttemptIds:")
                && l.Contains("skippedOtherSession=1"));
        }

        [Fact]
        public void CollectReFlyAttemptOwnedRecordingIds_IdentifiesTheAttemptBySession()
        {
            var marker = Marker(SessionS, ForkId, OriginId, "rp_t");
            var tree = BuildTree(TreeId, new[] { "rp_t" },
                Rec(OriginId, 50.0, MergeState.Immutable),
                Provisional(Rec(ForkId, 55.0, MergeState.NotCommitted), SessionS, "rp_t", OriginId),
                // The provisional's optimizer tail: the split copies both stamps.
                Provisional(Rec("rec_a_prime_tail", 70.0, MergeState.NotCommitted), SessionS, "rp_t", null),
                // Another session's merged fork on the same rewind point: committed history.
                Provisional(Rec(EarlierForkId, 52.0, MergeState.Immutable), "sess_s0", "rp_t", EarlierChildId),
                // A zombie provisional of another session aimed at the same slot.
                Provisional(Rec("rec_zombie", 56.0, MergeState.NotCommitted), "sess_dead", "rp_t", OriginId),
                // An unstamped NotCommitted fork aimed at the marker's slot.
                Provisional(Rec("rec_unstamped", 57.0, MergeState.NotCommitted), null, null, OriginId));

            var ids = MergeDialog.CollectReFlyAttemptOwnedRecordingIds(tree, marker);

            Assert.Equal(new[] { ForkId, "rec_a_prime_tail", "rec_unstamped" },
                ids.OrderBy(id => id, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void DiscardOfFreshSession_LeavesOtherTreesRows()
        {
            // A session that never merged has no row naming its provisional; an unrelated tree's
            // rows stay.
            InstallCommittedTree("tree_x", null,
                Rec("rec_x_origin", 20.0, MergeState.Immutable, "tree_x"),
                Rec("rec_x_fork", 25.0, MergeState.Immutable, "tree_x"));
            InstallCommittedTree(TreeId, new[] { "rp_t" }, Rec(OriginId, 50.0, MergeState.CommittedProvisional));
            var provisional = Rec("rec_provisional", 55.0, MergeState.NotCommitted);
            provisional.CreatingSessionId = SessionS;
            RecordingStore.AddProvisional(provisional);
            var marker = Marker(SessionS, "rec_provisional", OriginId, "rp_t");
            var scenario = Memory(s =>
            {
                s.RewindPoints.Add(Rp("rp_t"));
                s.RecordingSupersedes.Add(Rel("rel_x", "rec_x_origin", "rec_x_fork"));
                s.LedgerTombstones.Add(Tomb("tomb_x", "act_x_penalty", "rec_x_fork"));
                s.ActiveReFlySessionMarker = marker;
            });
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch, EditorFacility.VAB);

            Assert.Equal(new[] { "rel_x" }, scenario.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Equal(new[] { "tomb_x" }, scenario.LedgerTombstones.Select(t => t.TombstoneId));
        }

        [Fact]
        public void StepA_BumpsBothStateVersions_SoCachedViewsRebuild()
        {
            InstallMergedReFlyTree();
            AddDeathAction();
            var memory = Memory(s =>
            {
                s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId));
                s.LedgerTombstones.Add(Tomb("tomb_a", DeathActionId, ForkId));
            });
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            var fresh = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(fresh);
            Invoke(fresh, "LoadRewindStagingState", SaveNode(null));
            EffectiveState.ResetCachesForTesting();
            Assert.True(ErsHas(OriginId));
            Assert.True(ElsHas(DeathActionId));
            int supersedeVersion = fresh.SupersedeStateVersion;
            int tombstoneVersion = fresh.TombstoneStateVersion;

            fresh.ApplyInSessionStagedStateHandoffStepA(EarlyLoadKind.InSession);

            Assert.True(fresh.SupersedeStateVersion > supersedeVersion);
            Assert.True(fresh.TombstoneStateVersion > tombstoneVersion);
            Assert.False(ErsHas(OriginId), "the cached ERS must rebuild from the installed rows");
            Assert.False(ElsHas(DeathActionId), "the cached ELS must rebuild from the installed tombstones");
        }

        [Fact]
        public void DiscardReFly_StepA_ClearsTheLoadedMarkerBeforeTheSweep()
        {
            // The marker half of step A, observed before LoadTimeSweep.Run could clear a loaded
            // marker on its own: a Discard Re-fly load ends the session whatever the node holds.
            var memory = Memory(null);
            ConfigNode saved = SaveNode(s => s.ActiveReFlySessionMarker =
                Marker(SessionS, "rec_provisional", OriginId, "rp_t"));
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            var fresh = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(fresh);
            Invoke(fresh, "LoadRewindStagingState", saved);
            Assert.NotNull(fresh.ActiveReFlySessionMarker);

            fresh.ApplyInSessionStagedStateHandoffStepA(EarlyLoadKind.DiscardReFly);

            Assert.Null(fresh.ActiveReFlySessionMarker);
            Assert.Contains(logLines, l => l.Contains("In-session staged lists from memory:")
                && l.Contains("marker source=memory(none; loaded=" + SessionS + ")"));
        }

        [Fact]
        public void InSessionLoad_StepA_LeavesTheLoadedMarkerToTheSweep()
        {
            // Mirror: on the in-session kinds the marker follows the save (step 1 of the sweep
            // validates it); memory's marker never replaces it.
            var memory = Memory(s => s.ActiveReFlySessionMarker = Marker("sess_memory", "rec_m", OriginId, "rp_t"));
            ConfigNode saved = SaveNode(s => s.ActiveReFlySessionMarker =
                Marker(SessionS, "rec_provisional", OriginId, "rp_t"));
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            var fresh = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(fresh);
            Invoke(fresh, "LoadRewindStagingState", saved);

            fresh.ApplyInSessionStagedStateHandoffStepA(EarlyLoadKind.InSession);

            Assert.Equal(SessionS, fresh.ActiveReFlySessionMarker.SessionId);
            Assert.Contains(logLines, l => l.Contains("In-session staged lists from memory:")
                && l.Contains("marker source=save;"));
        }

        // =====================================================================
        // The merge journal
        // =====================================================================

        [Fact]
        public void Quickload_StaleJournalOnDisk_MemoryFinishedIt_IsDropped()
        {
            var memory = Memory(null);
            ConfigNode saved = SaveNode(s => s.ActiveMergeJournal = new MergeJournal
            {
                JournalId = "mj_stale",
                SessionId = "sess_done",
                Phase = MergeJournal.Phases.Durable1Done,
            });

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Null(loaded.ActiveMergeJournal);
            Assert.Contains(logLines, l => l.Contains("In-session staged lists from memory:")
                && l.Contains("journal installed=none loadedFromSave=mj_stale@Durable1Done"));
        }

        [Fact]
        public void InFlightJournal_LoadedJournalStands_Warns()
        {
            var memory = Memory(s => s.ActiveMergeJournal = new MergeJournal
            {
                JournalId = "mj_live",
                SessionId = "sess_live",
                Phase = MergeJournal.Phases.Supersede,
            });
            ConfigNode saved = SaveNode(s => s.ActiveMergeJournal = new MergeJournal
            {
                JournalId = "mj_disk",
                SessionId = "sess_live",
                Phase = MergeJournal.Phases.Begin,
            });

            var loaded = Load(memory, saved, EarlyLoadKind.InSession);

            Assert.Equal("mj_disk", loaded.ActiveMergeJournal.JournalId);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("In-session handoff kept the loaded merge journal")
                && l.Contains("mj_live@Supersede"));
        }

        // =====================================================================
        // Drops: every reason, and consume-once
        // =====================================================================

        [Fact]
        public void ColdLoad_DropsHandoff_ListsFollowTheSave()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            ConfigNode saved = SaveNode(s => s.RecordingSupersedes.Add(Rel("rel_disk", "o2", "n2")));

            var loaded = Load(memory, saved, EarlyLoadKind.Cold);

            Assert.Equal(new[] { "rel_disk" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.False(InSessionStagedStateHandoff.HasPending);
            Assert.False(loaded.InSessionRewindPointPartitionPendingForTesting);
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=cold-load"));
        }

        [Fact]
        public void PlainRewind_RewindCarryOwns()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            ConfigNode saved = SaveNode(null);
            RewindContext.BeginRewind(30.0, default(BudgetSummary), 0, 0, 0f);
            RewindCarry.CaptureRewindStagedListsForRewind(memory, "Rewind");

            var loaded = Load(memory, saved, EarlyLoadKind.PlainRewind);

            // The rewind carry installed memory's rows, not the handoff.
            Assert.Equal(new[] { "rel_mem" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Contains(logLines, l => l.Contains("Staged lists carried across rewind:"));
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=rewind-carry-owns"));
            Assert.DoesNotContain(logLines, l => l.Contains("In-session staged lists from memory:"));
        }

        [Fact]
        public void ReFlyStart_BundleOwns()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            ConfigNode saved = SaveNode(s => s.RecordingSupersedes.Add(Rel("rel_disk", "o2", "n2")));

            var loaded = Load(memory, saved, EarlyLoadKind.ReFlyStart);

            // The bundle restore (RewindInvoker.ConsumePostLoad, later in OnLoad) owns the lists.
            Assert.Equal(new[] { "rel_disk" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=refly-bundle-owns"));
        }

        [Fact]
        public void SaveFolderChanged_DropsHandoff()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            currentSaveFolder = "some-other-save";
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, capture: false);

            Assert.Empty(loaded.RecordingSupersedes);
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=save-folder-changed"));
        }

        [Fact]
        public void NoHandoff_InSessionLoad_KeepsTheSave_AndWarns()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            ConfigNode saved = SaveNode(s => s.RecordingSupersedes.Add(Rel("rel_disk", "o2", "n2")));

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, capture: false);

            Assert.Equal(new[] { "rel_disk" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("In-session load found no staged-list handoff"));
        }

        [Fact]
        public void TwoOnLoadsOneCapture_TheSecondFindsNone()
        {
            // Consume-once: a second OnLoad with no teardown in between (not a stock shape:
            // every scene load destroys the scenario first) must not re-apply the first
            // load's memory.
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            ConfigNode saved = SaveNode(null);

            var first = Load(memory, saved, EarlyLoadKind.InSession);
            Assert.Single(first.RecordingSupersedes);
            logLines.Clear();
            var second = Load(null, saved, EarlyLoadKind.InSession);

            Assert.Empty(second.RecordingSupersedes);
            Assert.Contains(logLines, l => l.Contains("In-session load found no staged-list handoff"));
        }

        [Fact]
        public void Capture_SkipsBeforeAnyCompletedLoad()
        {
            InitialLoadDone = false;
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));

            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);

            Assert.False(InSessionStagedStateHandoff.HasPending);
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff capture skipped reason=no-completed-load"));
        }

        [Fact]
        public void Capture_SkipsWhenThisInstanceNeverReachedStepA_AndDropsTheOlderHandoff()
        {
            // An OnLoad that threw before the staging load and step A leaves empty or half-built
            // lists; capturing them would install them over the next load's save. The handoff that
            // OnLoad never took predates it, so it goes too: the next load keeps its save's lists.
            InstallMergedReFlyTree();
            var predecessor = Memory(s => s.RecordingSupersedes.Add(Rel("rel_older", "o_old", "n_old")));
            predecessor.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            Assert.True(InSessionStagedStateHandoff.HasPending);
            var broken = NewScenario();
            ParsekScenario.SetInstanceForTesting(broken);
            Assert.False(broken.InSessionStagedStateLoadedForTesting);

            broken.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);

            Assert.False(InSessionStagedStateHandoff.HasPending);
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=staged-state-not-loaded"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("Staged-list handoff capture skipped reason=staged-state-not-loaded site=OnDestroy")
                && l.Contains("the older handoff it never took is dropped"));
            var loaded = Load(null, SaveNode(s => s.RecordingSupersedes.Add(Rel("rel_a", OriginId, ForkId))),
                EarlyLoadKind.InSession);
            Assert.Equal(new[] { "rel_a" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.True(loaded.InSessionStagedStateLoadedForTesting, "step A marks the new instance loaded");
        }

        [Fact]
        public void Capture_IsASnapshot_AndAReplacedCaptureWarns()
        {
            var memory = Memory(s => s.RecordingSupersedes.Add(Rel("rel_mem", "o", "n")));
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
            memory.RecordingSupersedes.Add(Rel("rel_late", "o3", "n3"));
            memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnAwake);
            memory.RecordingSupersedes.Add(Rel("rel_later", "o4", "n4"));
            ConfigNode saved = SaveNode(null);

            var loaded = Load(memory, saved, EarlyLoadKind.InSession, capture: false);

            Assert.Equal(new[] { "rel_mem", "rel_late" }, loaded.RecordingSupersedes.Select(r => r.RelationId));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("Staged-list handoff replaced an unconsumed one (captured reason=OnDestroy"));
            Assert.Contains(logLines, l => l.Contains("Staged-list handoff captured reason=OnAwake")
                && l.Contains("supersedes=2"));
        }

        [Fact]
        public void Drop_EveryReasonLogsAndClears()
        {
            foreach (string reason in InSessionStagedStateHandoff.DropReasons)
            {
                var memory = Memory(null);
                memory.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
                InSessionStagedStateHandoff.Drop(reason);
                Assert.False(InSessionStagedStateHandoff.HasPending, reason);
                Assert.Contains(logLines, l => l.Contains("Staged-list handoff dropped reason=" + reason));
            }
        }

        // =====================================================================
        // Pure decisions
        // =====================================================================

        [Theory]
        [InlineData((int)EarlyLoadKind.Cold, "f", "f", InSessionStagedStateHandoff.DropColdLoad)]
        [InlineData((int)EarlyLoadKind.PlainRewind, "f", "f", InSessionStagedStateHandoff.DropRewindCarryOwns)]
        [InlineData((int)EarlyLoadKind.ReFlyStart, "f", "f", InSessionStagedStateHandoff.DropReFlyBundleOwns)]
        [InlineData((int)EarlyLoadKind.DiscardReFly, "f", "f", null)]
        [InlineData((int)EarlyLoadKind.InSession, "f", "f", null)]
        [InlineData((int)EarlyLoadKind.InSession, "f", "g", InSessionStagedStateHandoff.DropSaveFolderChanged)]
        [InlineData((int)EarlyLoadKind.DiscardReFly, null, "g", InSessionStagedStateHandoff.DropSaveFolderChanged)]
        [InlineData((int)EarlyLoadKind.Cold, "f", "g", InSessionStagedStateHandoff.DropColdLoad)]
        public void DecideStepA_Pure(int early, string captured, string current, string expected)
        {
            Assert.Equal(expected, InSessionStagedStateHandoff.DecideStepA((EarlyLoadKind)early, captured, current));
        }

        [Theory]
        [InlineData(true, false, true, true, null)]
        [InlineData(false, false, true, false, "no-completed-load")]
        [InlineData(true, true, true, false, "inert-game-mode")]
        [InlineData(true, false, false, false, "staged-state-not-loaded")]
        [InlineData(false, false, false, false, "no-completed-load")]
        public void ShouldCapture_Pure(bool initialLoadDone, bool inert, bool stagedStateLoaded, bool expected, string skip)
        {
            Assert.Equal(expected, InSessionStagedStateHandoff.ShouldCapture(
                initialLoadDone, inert, stagedStateLoaded, out string reason));
            Assert.Equal(skip, reason);
        }

        public static IEnumerable<object[]> PartitionCases()
        {
            // id, inMemory, inSave, memorySessionScoped, saveSessionScoped, ownerCommitted, expectedKept, expectedSource
            yield return new object[] { "session-both", true, true, true, true, false, true, "memory" };
            yield return new object[] { "session-memory-only", true, false, true, false, true, true, "memory" };
            yield return new object[] { "session-save-only", false, true, false, true, false, true, "save" };
            yield return new object[] { "committed-both", true, true, false, true, true, true, "memory" };
            yield return new object[] { "committed-memory-only", true, false, false, false, true, true, "memory" };
            yield return new object[] { "committed-save-only", false, true, false, false, true, false, null };
            yield return new object[] { "follow-both", true, true, false, true, false, true, "save" };
            yield return new object[] { "follow-memory-only", true, false, false, false, false, false, null };
            yield return new object[] { "follow-save-only", false, true, false, false, false, true, "save" };
        }

        [Theory]
        [MemberData(nameof(PartitionCases))]
        public void MergeRewindPointsByOwner_Pure(string id, bool inMemory, bool inSave,
            bool memorySessionScoped, bool saveSessionScoped, bool ownerCommitted, bool expectedKept, string expectedSource)
        {
            var mem = inMemory ? Rp(id, memorySessionScoped, memorySessionScoped ? SessionS : null) : null;
            var disk = inSave ? Rp(id, saveSessionScoped, saveSessionScoped ? SessionS : null) : null;
            var memory = mem != null ? new List<RewindPoint> { mem } : new List<RewindPoint>();
            var loaded = disk != null ? new List<RewindPoint> { disk } : new List<RewindPoint>();
            var decisions = new List<string>();

            var merged = InSessionStagedStateHandoff.MergeRewindPointsByOwner(
                memory, loaded, rp => ownerCommitted, out RewindPointPartitionCounts counts, decisions);

            Assert.Equal(expectedKept, merged.Count == 1);
            if (expectedSource == "memory") Assert.Same(mem, merged[0]);
            if (expectedSource == "save") Assert.Same(disk, merged[0]);
            Assert.Single(decisions);
            Assert.StartsWith(id + ":", decisions[0]);
            int total = counts.SessionScoped + counts.CommittedKept + counts.CommittedMemoryOnlyKept
                + counts.CommittedSaveOnlyDropped + counts.FollowSaveKept + counts.FollowSaveMemoryOnlyDropped;
            Assert.Equal(1, total);
        }

        [Fact]
        public void MergeRewindPointsByOwner_KeepsSaveOrderThenMemoryOnly()
        {
            var memory = new List<RewindPoint> { Rp("m1"), Rp("s2"), null, Rp("m3") };
            var loaded = new List<RewindPoint> { Rp("s1"), Rp("s2"), new RewindPoint { RewindPointId = null } };

            var merged = InSessionStagedStateHandoff.MergeRewindPointsByOwner(
                memory, loaded, rp => true, out RewindPointPartitionCounts counts);

            Assert.Equal(new[] { "s2", null, "m1", "m3" }, merged.Select(r => r.RewindPointId));
            Assert.Same(memory[1], merged[0]);
            Assert.Equal(1, counts.CommittedKept);
            Assert.Equal(2, counts.CommittedMemoryOnlyKept);
            Assert.Equal(1, counts.CommittedSaveOnlyDropped);
            Assert.Equal(1, counts.FollowSaveKept);
        }

        [Fact]
        public void CollectCommittedTreeRewindLinks_ReadsBothLinks()
        {
            var tree = BuildTree("t", new[] { "rp_1" }, Rec("r", 0.0, MergeState.Immutable, "t"));
            tree.BranchPoints.Add(new BranchPoint { Id = "bp_without_rp" });

            InSessionStagedStateHandoff.CollectCommittedTreeRewindLinks(
                new[] { tree, null }, out HashSet<string> bps, out HashSet<string> rps);

            Assert.Equal(new[] { "bp_rp_1", "bp_without_rp" }, bps.OrderBy(s => s));
            Assert.Equal(new[] { "rp_1" }, rps);
        }

        // =====================================================================
        // The lost switch link repair (SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES) on an in-session load
        // =====================================================================

        /// <summary>A 1.0.5 copy of tree "tsl": "ship" (version 4, UT 0 to 1000, no crew, no link)
        /// flown on in "ship-on" under the switch "bp-on" at UT 1500.</summary>
        private static RecordingTree LostSwitchLinkTree()
        {
            var t = new RecordingTree { Id = "tsl", TreeName = "tsl", RootRecordingId = "ship" };
            foreach (string id in new[] { "ship", "ship-on" })
            {
                Recording r = id == "ship"
                    ? Flown(id, 500u, 1, MergeState.Immutable, 0.0, 500.0, 1000.0)
                    : Flown(id, 500u, 1, MergeState.Immutable, 1500.0, 1800.0, 2000.0);
                r.TreeId = t.Id;
                r.SplitRuleVersion = 4;
                r.TerminalStateValue = TerminalState.Landed;
                var vessel = new ConfigNode("VESSEL");
                vessel.AddValue("type", "Probe");
                vessel.AddNode("PART").AddValue("name", "probeCoreOcto");
                r.VesselSnapshot = vessel;
                r.GhostVisualSnapshot = vessel.CreateCopy();
                t.AddOrReplaceRecording(r);
            }
            t.Recordings["ship-on"].ParentBranchPointId = "bp-on";
            t.BranchPoints.Add(new BranchPoint { Id = "bp-on", UT = 1500, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "ship-on" } });
            return t;
        }

        /// <summary>
        /// An in-session load restores the active and pending copies before step B merges memory's
        /// rewind points, so the list the repair would read for its offer gate is not yet the one the
        /// load keeps. A copy with a committed copy only mirrors it and reads no point, so it goes on;
        /// a copy without one waits for the next cold load (one line). After step B the same copy is
        /// repaired.
        /// catches: an in-session copy judged against the save's rewind points before memory's join.
        /// </summary>
        [Fact]
        public void LostSwitchLinkRepair_InSessionCopyWithoutCommittedTree_WaitsUntilThePointsAreFinal()
        {
            UseTempSaveRoot();
            var memory = Memory(s => s.RewindPoints.Add(Rp("rp_t")));
            ConfigNode saved = SaveNode(null);
            RecordingTree copy = LostSwitchLinkTree();
            RecordingTree mirrored = LostSwitchLinkTree();
            LostSwitchLinkTally waited = null, mirroredTally = null;
            var loaded = Load(memory, saved, EarlyLoadKind.InSession, afterStepA: fresh =>
            {
                Assert.True(fresh.InSessionRewindPointPartitionPendingForTesting);
                logLines.Clear();
                waited = ParsekScenario.RestoreLostSwitchLinksOnLoad(copy, "TryRestoreActiveTreeNode", isCopy: true);

                RecordingTree committed = LostSwitchLinkTree();
                committed.Recordings["ship"].ChildBranchPointId = "bp-on";
                RecordingStore.AddCommittedTreeForTesting(committed);
                mirroredTally = ParsekScenario.RestoreLostSwitchLinksOnLoad(mirrored, "TryRestorePendingTreeNode", isCopy: true);
                RecordingStore.ResetForTesting();
            });

            Assert.Equal(0, waited.Restored);
            Assert.Equal(1, waited.Reasons[LostSwitchLinkRepair.SkipRewindPointsNotFinal]);
            Assert.Null(copy.Recordings["ship"].ChildBranchPointId);
            string line = Assert.Single(logLines, l => l.Contains("lost switch links left tree=tsl"));
            Assert.Contains("[INFO][SplitParentLinks] TryRestoreActiveTreeNode: lost switch links left tree=tsl rows=1 " +
                "reason=rewind-points-not-final recs=ship", line);
            Assert.Equal(1, mirroredTally.Restored);
            Assert.Equal("bp-on", mirrored.Recordings["ship"].ChildBranchPointId);

            Assert.False(loaded.InSessionRewindPointPartitionPendingForTesting);
            Assert.Equal(1, ParsekScenario.RestoreLostSwitchLinksOnLoad(copy, "test", isCopy: true).Restored);
            Assert.Equal("bp-on", copy.Recordings["ship"].ChildBranchPointId);
        }
    }
}
