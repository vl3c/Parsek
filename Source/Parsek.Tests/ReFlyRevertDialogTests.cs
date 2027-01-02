using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Phase 12 of Rewind-to-Staging (design §6.7 + §6.14 + §10.6): guards the
    /// three callback handlers on <see cref="RevertInterceptor"/> and the prefix
    /// gate that decides whether the stock
    /// <see cref="FlightDriver.RevertToLaunch"/> runs.
    ///
    /// <para>
    /// The actual <see cref="PopupDialog"/> rendering cannot be exercised
    /// from xUnit (no live Unity UI canvas), so the tests drive the
    /// callback-wiring side directly via <see cref="RevertInterceptor.RetryHandler"/>,
    /// <see cref="RevertInterceptor.DiscardReFlyHandler"/>,
    /// <see cref="RevertInterceptor.CancelHandler"/>, plus the prefix gate
    /// via <see cref="RevertInterceptor.ShouldBlock"/>.
    /// </para>
    /// </summary>
    [Collection("Sequential")]
    public class ReFlyRevertDialogTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public ReFlyRevertDialogTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            TreeDiscardPurge.ResetTestOverrides();
            TreeDiscardPurge.ResetCallCountForTesting();
            RevertInterceptor.ResetTestOverrides();
            ReFlyRevertDialog.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
        }

        public void Dispose()
        {
            // Defense-in-depth: no test in this file should trigger PurgeTree.
            // An unexpected increment here catches a future regression even if
            // a new test forgets to assert on the counter directly.
            Assert.Equal(0, TreeDiscardPurge.PurgeTreeCountForTesting);

            ReFlyRevertDialog.ResetForTesting();
            RevertInterceptor.ResetTestOverrides();
            TreeDiscardPurge.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
        }

        // ---------- Helpers ---------------------------------------------

        private const string ProvisionalRecId = "rec_provisional_p12";

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return (T)field.GetValue(target);
        }

        private static ReFlySessionMarker MakeMarker(
            string sessionId = "sess_p12_test",
            string treeId = "tree_p12_test",
            string rpId = "rp_p12_test",
            string originId = "rec_origin_p12",
            string activeReFlyRecordingId = ProvisionalRecId)
        {
            return new ReFlySessionMarker
            {
                SessionId = sessionId,
                TreeId = treeId,
                ActiveReFlyRecordingId = activeReFlyRecordingId,
                OriginChildRecordingId = originId,
                RewindPointId = rpId,
                InvokedUT = 42.0,
                InvokedRealTime = "2026-04-18T00:00:00.000Z",
            };
        }

        private static RewindPoint MakeRewindPoint(
            string rpId, string originId,
            bool sessionProvisional = true,
            string creatingSessionId = "sess_p12_test")
        {
            return new RewindPoint
            {
                RewindPointId = rpId,
                BranchPointId = "bp_p12",
                UT = 0.0,
                QuicksaveFilename = rpId + ".sfs",
                SessionProvisional = sessionProvisional,
                CreatingSessionId = creatingSessionId,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot
                    {
                        SlotIndex = 0,
                        OriginChildRecordingId = originId,
                        Controllable = true,
                    },
                },
            };
        }

        private static ParsekScenario InstallScenario(
            ReFlySessionMarker marker = null,
            List<RewindPoint> rps = null,
            List<RecordingSupersedeRelation> supersedes = null,
            List<LedgerTombstone> tombstones = null,
            MergeJournal journal = null)
        {
            var scenario = new ParsekScenario
            {
                RewindPoints = rps ?? new List<RewindPoint>(),
                RecordingSupersedes = supersedes ?? new List<RecordingSupersedeRelation>(),
                LedgerTombstones = tombstones ?? new List<LedgerTombstone>(),
                ActiveReFlySessionMarker = marker,
                ActiveMergeJournal = journal,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            return scenario;
        }

        private static Recording AddProvisional(string sessionId, string recId = ProvisionalRecId)
        {
            var rec = new Recording
            {
                RecordingId = recId,
                MergeState = MergeState.NotCommitted,
                CreatingSessionId = sessionId,
                VesselName = "p12_provisional",
            };
            RecordingStore.AddProvisional(rec);
            return rec;
        }

        private static void InstallQuicksaveExistsOverride(bool exists = true)
        {
            RevertInterceptor.DiscardReFlyQuicksaveExistsForTesting = _ => exists;
        }

        private sealed class DiscardCaptures
        {
            public RewindPoint LoadGameRp;
            public string LoadGameTempName;
            public int LoadGameCalls;

            public GameScenes? SceneTarget;
            public EditorFacility SceneFacility;
            public int SceneCalls;

            public List<string> ScreenMessages = new List<string>();
        }

        private static DiscardCaptures WireDiscardSeams(bool wireScene = true)
        {
            var caps = new DiscardCaptures();
            RevertInterceptor.DiscardReFlyLoadGameForTesting = (rp, name) =>
            {
                caps.LoadGameRp = rp;
                caps.LoadGameTempName = name;
                caps.LoadGameCalls++;
            };
            if (wireScene)
            {
                RevertInterceptor.DiscardReFlyLoadSceneForTesting = (scene, facility) =>
                {
                    caps.SceneTarget = scene;
                    caps.SceneFacility = facility;
                    caps.SceneCalls++;
                };
            }
            RevertInterceptor.ScreenMessagePostForTesting = msg => caps.ScreenMessages.Add(msg);
            return caps;
        }

        // ---------- Retry -----------------------------------------------

        [Fact]
        public void RetryCallback_GeneratesFreshSession_ClearsMarker_ReinvokesRewind()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var scenario = InstallScenario(marker: marker,
                rps: new List<RewindPoint> { rp });

            RewindPoint capturedRp = null;
            ChildSlot capturedSlot = null;
            RevertInterceptor.RewindInvokeStartForTesting = (r, s) =>
            {
                capturedRp = r;
                capturedSlot = s;
            };

            RevertInterceptor.RetryHandler(marker);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.NotNull(capturedRp);
            Assert.Equal(rp.RewindPointId, capturedRp.RewindPointId);
            Assert.NotNull(capturedSlot);
            Assert.Equal(0, capturedSlot.SlotIndex);
            Assert.Equal(marker.OriginChildRecordingId, capturedSlot.OriginChildRecordingId);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=retry")
                && l.Contains("sess=" + marker.SessionId));
        }

        [Fact]
        public void RetryCallback_UnresolvedRp_AbortsWithoutInvokingRewind()
        {
            var marker = MakeMarker();
            var scenario = InstallScenario(marker: marker);

            bool invoked = false;
            RevertInterceptor.RewindInvokeStartForTesting = (_, __) => invoked = true;

            RevertInterceptor.RetryHandler(marker);

            Assert.False(invoked);
            Assert.Same(marker, scenario.ActiveReFlySessionMarker);
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("RetryHandler: cannot resolve rp="));
        }

        // ---------- Discard Re-fly --------------------------------------

        [Fact]
        public void DiscardReFly_LaunchContext_ClearsSessionArtifacts_LoadsRpQuicksave_TransitionsToKSC()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var rec = AddProvisional(marker.SessionId);
            var scenario = InstallScenario(marker: marker,
                rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Session artifacts cleared.
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Null(scenario.ActiveMergeJournal);

            // Provisional gone.
            Assert.DoesNotContain(RecordingStore.CommittedRecordings, r => r?.RecordingId == rec.RecordingId);

            // Origin RP promoted.
            Assert.False(rp.SessionProvisional);
            Assert.Null(rp.CreatingSessionId);

            // LoadGame + LoadScene seams hit.
            Assert.Equal(1, caps.LoadGameCalls);
            Assert.Same(rp, caps.LoadGameRp);
            Assert.StartsWith("Parsek_Rewind_discard_", caps.LoadGameTempName);
            Assert.Equal(1, caps.SceneCalls);
            Assert.Equal(GameScenes.SPACECENTER, caps.SceneTarget);

            // No error toast.
            Assert.Empty(caps.ScreenMessages);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=discardReFly")
                && l.Contains("sess=" + marker.SessionId)
                && l.Contains("target=Launch")
                && l.Contains("dispatched=true"));
        }

        /// <summary>
        /// DISCARD-REFLY-LANDS-ON-PERSISTENT-NOT-THE-REWIND-POINT: the Space Center / editor start
        /// reloads persistent.sfs, so the loaded rewind-point game is written there after the
        /// load and before the scene request (stock's non-flight quickload order), for both
        /// targets.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DiscardReFly_WritesTheRewindPointGameToPersistent_AfterTheLoad_BeforeTheScene(bool launch)
        {
            RevertTarget target = launch ? RevertTarget.Launch : RevertTarget.Prelaunch;
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var order = new List<string>();
            RevertInterceptor.DiscardReFlyLoadGameForTesting = (r, name) => order.Add("load");
            RevertInterceptor.DiscardReFlyWritePersistentForTesting = () => { order.Add("persistent"); return true; };
            RevertInterceptor.DiscardReFlyLoadSceneForTesting = (scene, facility) => order.Add("scene");
            RevertInterceptor.ScreenMessagePostForTesting = _ => { };

            RevertInterceptor.DiscardReFlyHandler(marker, target, EditorFacility.SPH);

            Assert.Equal(new[] { "load", "persistent", "scene" }, order);
            Assert.Contains(logLines, l => l.Contains("[RewindSave]")
                && l.Contains("DiscardReFly: rewind point game written to persistent.sfs")
                && l.Contains("rp=" + rp.RewindPointId));
            Assert.Contains(logLines, l => l.Contains("End reason=discardReFly")
                && l.Contains("dispatched=true persistentWritten=true"));
        }

        /// <summary>A failed persistent write still dispatches the scene (the old landing).</summary>
        [Fact]
        public void DiscardReFly_PersistentWriteFails_StillDispatches()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();
            RevertInterceptor.DiscardReFlyWritePersistentForTesting = () => false;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(1, caps.SceneCalls);
            Assert.Contains(logLines, l => l.Contains("End reason=discardReFly")
                && l.Contains("dispatched=true persistentWritten=false"));
        }

        /// <summary>
        /// Without the seam, a stubbed load leaves no game to write: the handler skips the write
        /// instead of reaching into KSP.
        /// </summary>
        [Fact]
        public void DiscardReFly_StubbedLoad_SkipsThePersistentWrite()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Contains(logLines, l => l.Contains("load was stubbed, no game to write to persistent.sfs"));
            Assert.Contains(logLines, l => l.Contains("End reason=discardReFly")
                && l.Contains("persistentWritten=false"));
        }

        [Fact]
        public void SpliceLiveParsekScenarioNode_CarriesTheLiveNode_NotTheRewindPointOne()
        {
            // The rewind point's PARSEK node knows only the tree that existed at the split; the
            // live-saved one also holds a tree committed later. Writing the former to
            // persistent.sfs would let a crash's cold load reap the later tree's sidecars.
            var target = new ConfigNode("SCENARIO");
            target.AddValue("name", "ParsekScenario");
            target.AddNode("RECORDING_TREE").AddValue("id", "tree-at-rewind-point");
            var live = new ConfigNode("SCENARIO");
            live.AddValue("name", "ParsekScenario");
            live.AddValue("scene", "5, 7, 8");
            live.AddNode("RECORDING_TREE").AddValue("id", "tree-at-rewind-point");
            live.AddNode("RECORDING_TREE").AddValue("id", "tree-committed-later");

            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, live));

            ConfigNode[] trees = target.GetNodes("RECORDING_TREE");
            Assert.Equal(2, trees.Length);
            Assert.Equal("tree-committed-later", trees[1].GetValue("id"));
            Assert.Equal("ParsekScenario", target.GetValue("name"));
            Assert.Single(target.GetValues("name"));
            Assert.Equal("5, 7, 8", target.GetValue("scene"));
        }

        [Fact]
        public void SpliceLiveParsekScenarioNode_Refusals_LeaveTheTargetUntouched()
        {
            var target = new ConfigNode("SCENARIO");
            target.AddValue("name", "ParsekScenario");
            target.AddNode("RECORDING_TREE").AddValue("id", "tree-at-rewind-point");
            var other = new ConfigNode("SCENARIO");
            other.AddValue("name", "ResearchAndDevelopment");

            Assert.Equal("no live Parsek node in persistent.sfs",
                RevertInterceptor.SpliceLiveParsekScenarioNode(target, null));
            Assert.Equal("no Parsek node in the rewind point game",
                RevertInterceptor.SpliceLiveParsekScenarioNode(null, other));
            Assert.Equal("persistent.sfs node is not ParsekScenario",
                RevertInterceptor.SpliceLiveParsekScenarioNode(target, other));
            Assert.Single(target.GetNodes("RECORDING_TREE"));
            Assert.Equal("tree-at-rewind-point", target.GetNode("RECORDING_TREE").GetValue("id"));
        }

        private const string OtherCommittedRecId = "rec_other_committed_p12";

        /// <summary>
        /// Seeds what an abandoned attempt leaves behind: a pending science subject tagged to
        /// the attempt, an untagged one, an attempt-tagged FundsEarning row, and a row of an
        /// unrelated committed recording that must keep its tag.
        /// </summary>
        private static (GameAction attemptRow, GameAction otherRow) SeedAttemptScienceAndLedger()
        {
            GameStateRecorder.PendingScienceSubjects.Add(new PendingScienceSubject
            {
                subjectId = "crewReport@KerbinSrfLanded",
                science = 5f,
                subjectMaxValue = 10f,
                captureUT = 50.0,
                recordingId = ProvisionalRecId,
            });
            GameStateRecorder.PendingScienceSubjects.Add(new PendingScienceSubject
            {
                subjectId = "temperatureScan@KerbinSrfLanded",
                science = 3f,
                subjectMaxValue = 8f,
                captureUT = 55.0,
                recordingId = null,
            });
            var attemptRow = new GameAction
            {
                UT = 60.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 1200f,
                FundsSource = FundsEarningSource.ContractComplete,
                RecordingId = ProvisionalRecId,
            };
            var otherRow = new GameAction
            {
                UT = 30.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 400f,
                FundsSource = FundsEarningSource.ContractComplete,
                RecordingId = OtherCommittedRecId,
            };
            Ledger.AddAction(attemptRow);
            Ledger.AddAction(otherRow);
            return (attemptRow, otherRow);
        }

        [Fact]
        public void DiscardReFly_ClearsPendingScience_AndRemovesAttemptLedgerRows()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();
            var preInvoke = LedgerFingerprint();
            var (attemptRow, otherRow) = SeedAttemptScienceAndLedger();
            preInvoke.Add(Fingerprint(otherRow));

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Empty(GameStateRecorder.PendingScienceSubjects);
            Assert.DoesNotContain(attemptRow, Ledger.Actions);
            Assert.Equal(OtherCommittedRecId, otherRow.RecordingId);
            Assert.Equal(preInvoke.OrderBy(f => f, StringComparer.Ordinal), LedgerFingerprint().OrderBy(f => f, StringComparer.Ordinal));
            Assert.Contains(logLines, l =>
                l.Contains("[MergeDialog]")
                && l.Contains("PruneActiveReFlyAttemptOwnedTopology")
                && l.Contains("ledgerRowsRemoved=1"));
            Assert.Contains(logLines, l =>
                l.Contains("[INFO][Ledger]")
                && l.Contains("RemoveActionsForRecordings: removed=1")
                && l.Contains("callSite=RevertInterceptor:DiscardReFly"));
            Assert.DoesNotContain(logLines, l => l.Contains("ClearRecordingTagForRecordings"));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Discarded session end: pendingScienceCleared=2")
                && l.Contains("callSite=DiscardReFlyHandler:marker-cleared"));
        }

        [Fact]
        public void DiscardReFly_UnresolvableRp_StillClearsPendingScienceAndAttemptRows()
        {
            var marker = MakeMarker(rpId: "rp_missing_p12");
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker);
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();
            var (attemptRow, otherRow) = SeedAttemptScienceAndLedger();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(0, caps.SceneCalls);
            Assert.Empty(GameStateRecorder.PendingScienceSubjects);
            Assert.DoesNotContain(attemptRow, Ledger.Actions);
            Assert.Contains(otherRow, Ledger.Actions);
            Assert.Equal(OtherCommittedRecId, otherRow.RecordingId);
        }

        private static List<string> LedgerFingerprint()
            => Ledger.Actions.Select(Fingerprint).ToList();

        private static string Fingerprint(GameAction a)
            => a.ActionId + "|" + a.Type + "|" + (a.RecordingId ?? "") + "|"
                + a.FundsAwarded.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        [Fact]
        public void DiscardReFly_WithSceneHook_DoesNotArmSceneExitCommitSuppression()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.False(PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed);
            Assert.False(PendingTreeSlot.NextActiveTreeRestoreSuppressionArmedForTesting);
        }

        [Fact]
        public void DiscardReFly_DispatchFailure_ConsumesBothSuppressions()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams(wireScene: false);
            RevertInterceptor.DiscardReFlyDispatchSceneResultForTesting = (_, __) => false;
            int idTablesRebuilt = 0;
            VesselIdTables.ClearForTesting = () => { };
            VesselIdTables.RefillForTesting = why => idTablesRebuilt++;

            try
            {
                RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);
            }
            finally
            {
                VesselIdTables.ResetForTesting();
            }

            Assert.Equal(1, idTablesRebuilt);
            Assert.Equal(1, caps.LoadGameCalls);
            Assert.Equal(0, caps.SceneCalls);
            Assert.False(PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed);
            Assert.False(PendingTreeSlot.NextActiveTreeRestoreSuppressionArmedForTesting);
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("scene dispatch failed; consumed tree scene-exit"));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("scene dispatch failed; consumed active-tree"));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=discardReFly")
                && l.Contains("dispatched=false"));
        }

        [Fact]
        public void DiscardReFly_ArmsTheDiscardLoadIntent()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Prelaunch, EditorFacility.SPH);

            Assert.Equal(1, caps.LoadGameCalls);
            Assert.True(DiscardReFlyLoadIntent.IsArmed,
                "a successful Discard Re-fly load must leave the intent for its own OnLoad");
            // The rewind point's world holds the mission's other ships itself.
            Assert.DoesNotContain(logLines, l => l.Contains("Re-Fly session end ("));
            Assert.Equal(RevertTarget.Prelaunch, DiscardReFlyLoadIntent.ArmedTarget);
            Assert.Contains(logLines, l =>
                l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent armed target=Prelaunch sess=" + marker.SessionId)
                && l.Contains("expectedScene=EDITOR"));

            // The discard's own load (the editor) consumes it exactly once.
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.EDITOR, "test", out RevertTarget target, out _));
            Assert.Equal(RevertTarget.Prelaunch, target);
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
        }

        [Fact]
        public void DiscardReFly_DispatchFailure_ClearsTheIntent()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams(wireScene: false);
            RevertInterceptor.DiscardReFlyDispatchSceneResultForTesting = (_, __) => false;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(1, caps.LoadGameCalls);
            Assert.False(DiscardReFlyLoadIntent.IsArmed,
                "no scene load follows a failed dispatch, so the next OnLoad is not the discard's");
            Assert.Contains(logLines, l =>
                l.Contains("Re-Fly session end (discard-could-not-load): tree=" + marker.TreeId)
                && l.Contains("landingUT=42.0"));
            Assert.Contains(logLines, l =>
                l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent armed target=Launch"));
            Assert.Contains(logLines, l =>
                l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent cleared reason=DiscardReFly:scene-dispatch-failed target=Launch"));
        }

        [Fact]
        public void ResetTestOverrides_ClearsAnIntentTheStubbedLoadArmed()
        {
            // A stubbed LoadGame / LoadScene (the in-game ReFlyRevertDialog tests use the same
            // seams) arms the intent with no real load to consume it; the seam reset drops it.
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);
            Assert.True(DiscardReFlyLoadIntent.IsArmed);

            RevertInterceptor.ResetTestOverrides();

            Assert.False(DiscardReFlyLoadIntent.IsArmed);
        }

        [Fact]
        public void DiscardReFly_QuicksaveMissing_DoesNotArmTheIntent()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(false);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(0, caps.LoadGameCalls);
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
            Assert.DoesNotContain(logLines, l => l.Contains("DiscardReFly load intent armed"));
        }

        [Fact]
        public void SceneExitCommitSuppression_ConsumesOnce()
        {
            PendingTreeSlot.ArmNextTreeSceneExitCommitSuppression(
                "discardReFly sess=sess_guard target=Launch facility=--");

            Assert.True(PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed);
            Assert.True(PendingTreeSlot.TryConsumeNextTreeSceneExitCommitSuppression(
                GameScenes.SPACECENTER, out string reason));
            Assert.Contains("discardReFly", reason);
            Assert.False(PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed);
            Assert.False(PendingTreeSlot.TryConsumeNextTreeSceneExitCommitSuppression(
                GameScenes.SPACECENTER, out _));
        }

        [Fact]
        public void SceneExitCommitSuppression_DropsActiveTreeWithoutPendingStash()
        {
            var activeRecording = new Recording
            {
                RecordingId = "rec_refly_active_guard",
                VesselName = "ReFly Attempt",
                TreeId = "tree_refly_guard",
                MergeState = MergeState.NotCommitted,
                FilesDirty = true,
            };
            var tree = new RecordingTree
            {
                Id = "tree_refly_guard",
                TreeName = "ReFly Attempt",
                RootRecordingId = activeRecording.RecordingId,
                ActiveRecordingId = activeRecording.RecordingId,
            };
            tree.Recordings[activeRecording.RecordingId] = activeRecording;

            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            SetPrivateField(flight, "activeTree", tree);

            PendingTreeSlot.ArmNextTreeSceneExitCommitSuppression(
                "discardReFly sess=sess_guard target=Launch facility=--");

            flight.FinalizeTreeOnSceneChangeForTesting(GameScenes.SPACECENTER, 123.4);

            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.False(PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed);
            Assert.Null(GetPrivateField<RecordingTree>(flight, "activeTree"));
            Assert.True(activeRecording.FilesDirty,
                "Suppressed discard must not flush dirty sidecar state.");
            Assert.Contains(logLines, l =>
                l.Contains("[Flight]")
                && l.Contains("suppressed tree scene-exit commit")
                && l.Contains("without STASH"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Stashed pending tree") ||
                l.Contains("CommitTreeSceneExit"));
        }

        [Fact]
        public void DiscardReFly_PrelaunchContext_VAB_TransitionsToVAB_StartupCleanSetOnEditor()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Prelaunch, EditorFacility.VAB);

            Assert.Equal(1, caps.SceneCalls);
            Assert.Equal(GameScenes.EDITOR, caps.SceneTarget);
            Assert.Equal(EditorFacility.VAB, caps.SceneFacility);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=discardReFly")
                && l.Contains("target=Prelaunch")
                && l.Contains("facility=VAB")
                && l.Contains("dispatched=true"));
        }

        [Fact]
        public void DiscardReFly_PrelaunchContext_SPH_TransitionsToSPH_StartupCleanSetOnEditor()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Prelaunch, EditorFacility.SPH);

            Assert.Equal(1, caps.SceneCalls);
            Assert.Equal(GameScenes.EDITOR, caps.SceneTarget);
            Assert.Equal(EditorFacility.SPH, caps.SceneFacility);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=discardReFly")
                && l.Contains("target=Prelaunch")
                && l.Contains("facility=SPH")
                && l.Contains("dispatched=true"));
        }

        [Fact]
        public void DiscardReFly_DoesNotCallTreeDiscardPurge()
        {
            // Install state that would be wiped if TreeDiscardPurge ran.
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var sib = new RewindPoint
            {
                RewindPointId = "rp_sibling",
                BranchPointId = "bp_sibling",
                UT = 1.0,
                SessionProvisional = false,
                QuicksaveFilename = "rp_sibling.sfs",
            };

            var superRel = new RecordingSupersedeRelation
            {
                RelationId = "rsr_preserve",
                OldRecordingId = "rec_old",
                NewRecordingId = "rec_new",
                UT = 0.0,
            };
            var tomb = new LedgerTombstone
            {
                TombstoneId = "tomb_preserve",
                ActionId = "act_preserve",
                RetiringRecordingId = "rec_retiring",
                UT = 0.0,
            };

            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { rp, sib },
                supersedes: new List<RecordingSupersedeRelation> { superRel },
                tombstones: new List<LedgerTombstone> { tomb });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            // Trip a test seam on TreeDiscardPurge to prove no invocation.
            // Defense-in-depth: even if the counter wiring drifted, an
            // unexpected body execution would still set this flag (the
            // DeleteQuicksave hook only fires from PurgeTree's RP pass).
            bool purgeInvoked = false;
            TreeDiscardPurge.ReleaseQuicksaveForTesting = _ => { purgeInvoked = true; return true; };

            // Baseline the counter so this test reads its own delta rather
            // than picking up some prior resetter miss.
            TreeDiscardPurge.ResetCallCountForTesting();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.False(purgeInvoked,
                "DiscardReFly must not call TreeDiscardPurge.PurgeTree");

            // Primary assertion: direct counter check. PurgeTreeCountForTesting
            // increments at the VERY top of PurgeTree before any guards, so
            // this catches an attempted call even if every internal pass
            // early-returned.
            Assert.Equal(0, TreeDiscardPurge.PurgeTreeCountForTesting);

            // Sibling RP + supersede + tombstone preserved.
            Assert.Contains(scenario.RewindPoints, r => r?.RewindPointId == "rp_sibling");
            Assert.Single(scenario.RecordingSupersedes);
            Assert.Single(scenario.LedgerTombstones);
        }

        [Fact]
        public void DiscardReFly_SupersedeRelationsForOtherSplitsInTree_Preserved()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);

            var rel1 = new RecordingSupersedeRelation
            {
                RelationId = "rsr_other1",
                OldRecordingId = "rec_split_a_old",
                NewRecordingId = "rec_split_a_new",
                UT = 0.0,
            };
            var rel2 = new RecordingSupersedeRelation
            {
                RelationId = "rsr_other2",
                OldRecordingId = "rec_split_c_old",
                NewRecordingId = "rec_split_c_new",
                UT = 1.0,
            };

            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { rp },
                supersedes: new List<RecordingSupersedeRelation> { rel1, rel2 });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            int versionBefore = scenario.SupersedeStateVersion;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Both relations preserved.
            Assert.Equal(2, scenario.RecordingSupersedes.Count);
            Assert.Contains(scenario.RecordingSupersedes, r => r?.RelationId == "rsr_other1");
            Assert.Contains(scenario.RecordingSupersedes, r => r?.RelationId == "rsr_other2");

            Assert.True(scenario.SupersedeStateVersion > versionBefore,
                "SupersedeStateVersion must be bumped by DiscardReFly");
        }

        [Fact]
        public void DiscardReFly_TombstonesForOtherSplitsInTree_Preserved()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);

            var tomb = new LedgerTombstone
            {
                TombstoneId = "tomb_other",
                ActionId = "act_other",
                RetiringRecordingId = "rec_retiring_other",
                UT = 0.0,
            };

            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { rp },
                tombstones: new List<LedgerTombstone> { tomb });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            int tombVersionBefore = scenario.TombstoneStateVersion;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Single(scenario.LedgerTombstones);
            Assert.Equal("tomb_other", scenario.LedgerTombstones[0].TombstoneId);

            Assert.Equal(tombVersionBefore, scenario.TombstoneStateVersion);
        }

        [Fact]
        public void DiscardReFly_OtherRPsInTree_Preserved()
        {
            var marker = MakeMarker();
            var originRp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var other = new RewindPoint
            {
                RewindPointId = "rp_other",
                BranchPointId = "bp_other",
                UT = 5.0,
                SessionProvisional = false,
                QuicksaveFilename = "rp_other.sfs",
            };

            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { originRp, other });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(2, scenario.RewindPoints.Count);
            Assert.Contains(scenario.RewindPoints, r => r?.RewindPointId == "rp_other");
            Assert.Contains(scenario.RewindPoints, r => r?.RewindPointId == marker.RewindPointId);
        }

        [Fact]
        public void DiscardReFly_OriginRp_SurvivesLoadTimeSweep()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Simulate the post-load sweep in the fresh scenario. Marker is
            // null; the sweep's RP-discard pass would reap any
            // SessionProvisional=true RP not in the spare set.
            LoadTimeSweep.Run();

            Assert.Single(scenario.RewindPoints);
            var survivor = scenario.RewindPoints[0];
            Assert.Equal(marker.RewindPointId, survivor.RewindPointId);
            Assert.False(survivor.SessionProvisional,
                "Origin RP must stay persistent after LoadTimeSweep");
        }

        [Fact]
        public void DiscardReFly_OriginRp_PersistentWithStaleCreatingSessionId_CreatingSessionIdCleared()
        {
            // Defensive invariant test: an RP that is already persistent
            // (SessionProvisional=false) but still carries a stale
            // CreatingSessionId from a crashed prior session must have that
            // id cleared by Discard Re-fly regardless of the promotion branch.
            var marker = MakeMarker();
            var rp = MakeRewindPoint(
                marker.RewindPointId,
                marker.OriginChildRecordingId,
                sessionProvisional: false,
                creatingSessionId: "stale_session_id");
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            // Preconditions.
            Assert.False(rp.SessionProvisional);
            Assert.Equal("stale_session_id", rp.CreatingSessionId);

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Always-clear assertion: even though SessionProvisional was
            // already false (no promotion branch), CreatingSessionId must be
            // null after the handler runs.
            Assert.False(rp.SessionProvisional);
            Assert.Null(rp.CreatingSessionId);
        }

        [Fact]
        public void DiscardReFly_UnfinishedFlightsEntryForThisSplit_StaysVisible()
        {
            // Build a minimal open-crashed origin recording whose
            // ParentBranchPointId points at the RP's BranchPoint.
            // IsUnfinishedFlight returns true iff the recording is crashed,
            // ParentBranchPointId is present, an RP resolving to that
            // BranchPointId is in scenario.RewindPoints, AND the slot's
            // effective tip MergeState is CommittedProvisional (open).
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            rp.BranchPointId = "bp_origin";

            var origin = new Recording
            {
                RecordingId = marker.OriginChildRecordingId,
                VesselName = "origin_vessel",
                MergeState = MergeState.CommittedProvisional,
                TerminalStateValue = TerminalState.Destroyed,
                ParentBranchPointId = "bp_origin",
            };
            RecordingStore.AddCommittedInternal(origin);
            AddProvisional(marker.SessionId);

            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            Assert.True(EffectiveState.IsUnfinishedFlight(origin),
                "Precondition: origin should be Unfinished before Discard");

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.True(EffectiveState.IsUnfinishedFlight(origin),
                "Origin should still satisfy IsUnfinishedFlight after Discard");
            // IsUnfinishedFlight alone is not the row's visibility gate:
            // TryResolveUnfinishedFlight admits a recording whose slot anchor
            // cannot resolve, so the predicate stays true even for an origin
            // the attempt prune removed from the store. Store membership IS
            // the gate, so an over-broad attempt-id set reds here and nowhere
            // else.
            Assert.Contains(RecordingStore.CommittedRecordings,
                r => r?.RecordingId == marker.OriginChildRecordingId);
            // The RP the row resolves its BranchPointId through must survive
            // the same prune.
            Assert.Contains(ParsekScenario.Instance.RewindPoints,
                p => p?.RewindPointId == marker.RewindPointId);
        }

        [Fact]
        public void DiscardReFly_RemovesProvisionalFromCommittedRecordings()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var rec = AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            Assert.Contains(RecordingStore.CommittedRecordings, r => r?.RecordingId == rec.RecordingId);

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.DoesNotContain(RecordingStore.CommittedRecordings, r => r?.RecordingId == rec.RecordingId);
            // Discard now routes through MergeDialog.PruneActiveReFlyAttemptOwnedTopology,
            // which logs the removal via RemoveCommittedAttemptRecordings'
            // standard line. Test fixture has no in-memory tree set up, so
            // the helper takes the single-id fallback path (also logs a
            // Warn about the missing tree, which is the expected diagnostic
            // for that degenerate setup - the production Revert path always
            // has a live activeTree).
            Assert.Contains(logLines, l =>
                l.Contains("[RecordingStore]")
                && l.Contains("Removed Re-Fly attempt rec=" + rec.RecordingId));
        }

        [Fact]
        public void DiscardReFly_BumpsSupersedeStateVersion()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            int before = scenario.SupersedeStateVersion;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.True(scenario.SupersedeStateVersion > before,
                "SupersedeStateVersion must be bumped");
        }

        [Fact]
        public void DiscardReFly_RpQuicksaveMissing_LogsErrorAndShowsToast()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(false); // simulate missing file
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Marker + journal cleared (session artifacts still drop).
            Assert.Null(scenario.ActiveReFlySessionMarker);

            // Origin RP still promoted (so the next Rewind click works).
            Assert.False(rp.SessionProvisional);

            // LoadGame + LoadScene NOT called.
            Assert.Equal(0, caps.LoadGameCalls);
            Assert.Equal(0, caps.SceneCalls);

            // Error toast shown.
            Assert.Contains(caps.ScreenMessages, m => m.Contains("quicksave missing"));

            // Error log emitted.
            Assert.Contains(logLines, l =>
                l.Contains("[RewindSave]")
                && l.Contains("rewind point quicksave missing"));

            // End line still logs, with dispatched=false.
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=discardReFly")
                && l.Contains("dispatched=false"));
        }

        [Fact]
        public void DiscardReFly_JournalActive_HandlerRefuses_ShowsToast()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var rec = AddProvisional(marker.SessionId);
            var journal = new MergeJournal
            {
                JournalId = "journal_p12",
                SessionId = marker.SessionId,
                Phase = MergeJournal.Phases.Begin,
            };
            var scenario = InstallScenario(
                marker: marker,
                rps: new List<RewindPoint> { rp },
                journal: journal);
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Nothing touched: marker stays, journal stays, provisional stays,
            // origin RP stays session-provisional, scene not dispatched.
            Assert.Same(marker, scenario.ActiveReFlySessionMarker);
            Assert.Same(journal, scenario.ActiveMergeJournal);
            Assert.Contains(RecordingStore.CommittedRecordings, r => r?.RecordingId == rec.RecordingId);
            Assert.True(rp.SessionProvisional);
            Assert.Equal(0, caps.LoadGameCalls);
            Assert.Equal(0, caps.SceneCalls);

            Assert.Contains(caps.ScreenMessages, m => m.Contains("merge in progress"));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("refusing")
                && l.Contains("merge journal active"));
        }

        [Fact]
        public void DiscardReFly_JournalActive_DialogHidesDiscardButton()
        {
            var marker = MakeMarker();
            var journal = new MergeJournal
            {
                JournalId = "journal_gate",
                SessionId = marker.SessionId,
                Phase = MergeJournal.Phases.Begin,
            };
            InstallScenario(marker: marker, journal: journal);

            bool? includeDiscardSeen = null;
            ReFlyRevertDialog.ButtonsHookForTesting = (_, include) => includeDiscardSeen = include;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Launch,
                () => { }, () => { }, () => { });

            Assert.Equal(false, includeDiscardSeen);

            // Log-assertion: journal-gate log fires.
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("merge journal active")
                && l.Contains("Discard Re-fly button hidden"));
        }

        [Fact]
        public void DiscardReFly_NoJournal_DialogShowsDiscardButton()
        {
            var marker = MakeMarker();
            InstallScenario(marker: marker);

            bool? includeDiscardSeen = null;
            ReFlyRevertDialog.ButtonsHookForTesting = (_, include) => includeDiscardSeen = include;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Launch,
                () => { }, () => { }, () => { });

            Assert.Equal(true, includeDiscardSeen);
        }

        [Fact]
        public void DiscardReFly_NullMarker_LogsWarn_NoOp()
        {
            var scenario = InstallScenario(marker: null);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(null, RevertTarget.Launch);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("DiscardReFlyHandler: null marker"));
        }

        [Fact]
        public void DiscardReFly_UnresolvableRpId_ClearsMarker_NoSceneDispatch()
        {
            var marker = MakeMarker(rpId: "rp_missing_forever");
            // No matching RP in scenario.
            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(marker: marker);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Null(scenario.ActiveMergeJournal);
            Assert.Equal(0, caps.LoadGameCalls);
            Assert.Equal(0, caps.SceneCalls);
            Assert.Contains(caps.ScreenMessages, m => m.Contains("rewind point missing"));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("unresolvable rp=rp_missing_forever"));
        }

        [Fact]
        public void DiscardReFly_EmptyTreeId_StillClearsSessionArtifacts_StillDispatchesScene()
        {
            var marker = MakeMarker();
            marker.TreeId = null; // empty tree id no longer branches behavior
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            var scenario = InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            var caps = WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal(1, caps.LoadGameCalls);
            Assert.Equal(1, caps.SceneCalls);
            Assert.Equal(GameScenes.SPACECENTER, caps.SceneTarget);
        }

        [Fact]
        public void DiscardReFly_LogsEndReasonDiscardReFly()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            AddProvisional(marker.SessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Prelaunch, EditorFacility.SPH);

            int endLineCount = 0;
            foreach (var l in logLines)
            {
                if (l.Contains("[ReFlySession]")
                    && l.Contains("End reason=discardReFly")
                    && l.Contains("sess=" + marker.SessionId)
                    && l.Contains("target=Prelaunch")
                    && l.Contains("facility=SPH")
                    && l.Contains("dispatched=true"))
                {
                    endLineCount++;
                }
            }
            Assert.Equal(1, endLineCount);

            // Stale reason must NOT appear.
            Assert.DoesNotContain(logLines, l => l.Contains("End reason=fullRevert"));
        }

        // ---------- Cancel ----------------------------------------------

        [Fact]
        public void CancelCallback_LogsAndLeavesStateAlone()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var scenario = InstallScenario(marker: marker,
                rps: new List<RewindPoint> { rp });

            int rpCountBefore = scenario.RewindPoints.Count;
            var markerBefore = scenario.ActiveReFlySessionMarker;

            RevertInterceptor.CancelHandler(marker);

            Assert.Same(markerBefore, scenario.ActiveReFlySessionMarker);
            Assert.Equal(rpCountBefore, scenario.RewindPoints.Count);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Revert dialog cancelled")
                && l.Contains("sess=" + marker.SessionId));
        }

        // ---------- Backing out: Continue Flying and Esc ------------------

        [Theory]
        [InlineData("button")]
        [InlineData("escape")]
        public void ContinueFlying_GivesTheControlsBackThenRunsCancel(string via)
        {
            InputLockManager.lockStack[ReFlyRevertDialog.DialogLockId] = (ulong)ControlTypes.All;
            bool lockHeldAtCancel = true;
            int cancels = 0;
            try
            {
                ReFlyRevertDialog.ContinueFlying("sess_x", () =>
                {
                    cancels++;
                    lockHeldAtCancel = InputLockManager.lockStack.ContainsKey(ReFlyRevertDialog.DialogLockId);
                }, via);

                Assert.Equal(1, cancels);
                Assert.False(lockHeldAtCancel);
                Assert.False(ReFlyRevertDialog.DialogVisible);
                Assert.Contains(logLines, l => l.Contains("[ReFlySession]")
                    && l.Contains("Revert dialog closed via=" + via + " sess=sess_x"));
            }
            finally
            {
                InputLockManager.lockStack.Remove(ReFlyRevertDialog.DialogLockId);
            }
        }

        [Fact]
        public void ContinueFlying_AThrowingCancelStillGivesTheControlsBack()
        {
            InputLockManager.lockStack[ReFlyRevertDialog.DialogLockId] = (ulong)ControlTypes.All;
            ReFlyRevertDialog.ContinueFlying("sess_x", () => throw new InvalidOperationException("boom"), "escape");
            ReFlyRevertDialog.ContinueFlying("sess_x", null, "escape");

            Assert.False(InputLockManager.lockStack.ContainsKey(ReFlyRevertDialog.DialogLockId));
            Assert.Contains(logLines, l => l.Contains("Cancel callback threw: InvalidOperationException"));
        }

        // Stock's Esc runs no button, only the popup's OnDismiss: a dialog that locks every
        // control and sets none leaves the game with no controls and no pause menu.
        [Fact]
        public void EveryDialogThatLocksAllControls_SetsOnDismissOnEachPopup()
        {
            string root = System.IO.Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek");
            var owners = new List<string>();
            foreach (string file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/obj/") || norm.Contains("/InGameTests/")) continue;
                if (!SourceTextCache.ReadAllText(file).Contains("SetControlLock(ControlTypes.All,")) continue;
                string src = SourceScanText.ReadCode(file);
                if (!src.Contains("SetControlLock(ControlTypes.All,")) continue;
                owners.Add(System.IO.Path.GetFileName(file));
                Assert.Equal(Count(src, "= PopupDialog.SpawnPopupDialog("), Count(src, "popup.OnDismiss +="));
                Assert.Equal(Count(src, "PopupDialog.SpawnPopupDialog("), Count(src, "= PopupDialog.SpawnPopupDialog("));
            }
            owners.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "LaunchSiteRecoverDialog.cs", "MergeDialog.cs", "ReFlyRevertDialog.cs", "UnfinishedFlightSealHandler.cs" }, owners);
        }

        private static int Count(string text, string token)
        {
            int n = 0;
            for (int i = text.IndexOf(token, StringComparison.Ordinal); i >= 0;
                i = text.IndexOf(token, i + token.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        [Theory]
        // Continue Flying: stock left the menu open and the game paused behind it.
        [InlineData(true, false, 1)]
        // Esc: stock's own pause menu closes on the same key release; closed here first, it
        // would open again.
        [InlineData(true, true, 0)]
        // Reverted from the flight results, no pause menu.
        [InlineData(false, false, 0)]
        [InlineData(false, true, 0)]
        public void CancelHandler_ClosesAPauseMenuNobodyElseCloses(bool menuOpen, bool keyReleased, int closes)
        {
            int closed = 0;
            RevertInterceptor.PauseMenuOpenForTesting = () => menuOpen;
            RevertInterceptor.PauseKeyReleasedForTesting = () => keyReleased;
            RevertInterceptor.ClosePauseMenuForTesting = () => closed++;

            RevertInterceptor.CancelHandler(MakeMarker());

            Assert.Equal(closes, closed);
            Assert.Equal(menuOpen, logLines.Exists(l => l.Contains("cancelled with the pause menu still open")));
        }

        public enum StaysInFlight
        {
            RetryNoMarker, RetryNoRewindPoint, RetryNoSlot, RetryFuturePoint, RetryNotStarted,
            DiscardNoMarker, DiscardJournalActive, DiscardNoRewindPoint, DiscardNoQuicksave, DiscardNoSceneLoad,
        }

        /// <summary>
        /// A Retry or Discard Re-Fly that ends with the player still in flight closes the pause
        /// menu stock left open, by the cancel path's own rule about the key's frame.
        /// </summary>
        [Theory]
        [InlineData(StaysInFlight.RetryNoMarker)]
        [InlineData(StaysInFlight.RetryNoRewindPoint)]
        [InlineData(StaysInFlight.RetryNoSlot)]
        [InlineData(StaysInFlight.RetryFuturePoint)]
        [InlineData(StaysInFlight.RetryNotStarted)]
        [InlineData(StaysInFlight.DiscardNoMarker)]
        [InlineData(StaysInFlight.DiscardJournalActive)]
        [InlineData(StaysInFlight.DiscardNoRewindPoint)]
        [InlineData(StaysInFlight.DiscardNoQuicksave)]
        [InlineData(StaysInFlight.DiscardNoSceneLoad)]
        public void RefusedRetryOrDiscard_ClosesThePauseMenuStockLeftOpen(StaysInFlight why)
        {
            Assert.Equal(1, PauseMenuClosesAfter(why, keyReleased: false));
            Assert.Contains(logLines, l => l.Contains("with the pause menu still open: closing it"));
            Assert.Equal(0, PauseMenuClosesAfter(why, keyReleased: true));
        }

        private int PauseMenuClosesAfter(StaysInFlight why, bool keyReleased)
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var rps = new List<RewindPoint> { rp };
            MergeJournal journal = null;
            switch (why)
            {
                case StaysInFlight.RetryNoRewindPoint:
                case StaysInFlight.DiscardNoRewindPoint: rps.Clear(); break;
                case StaysInFlight.RetryNoSlot: rp.ChildSlots.Clear(); break;
                case StaysInFlight.RetryFuturePoint: rp.UT = 500.0; break;
                // StartInvoke's own gate refuses it, after the session is gone.
                case StaysInFlight.RetryNotStarted: rp.Corrupted = true; break;
                case StaysInFlight.DiscardJournalActive:
                    journal = new MergeJournal { JournalId = "j", SessionId = marker.SessionId };
                    break;
            }
            InstallScenario(marker: marker, rps: rps, journal: journal);
            InstallQuicksaveExistsOverride(why != StaysInFlight.DiscardNoQuicksave);
            WireDiscardSeams();
            RevertInterceptor.DiscardReFlyDispatchSceneResultForTesting = (_, __) => false;
            int closed = 0;
            RevertInterceptor.PauseMenuOpenForTesting = () => true;
            RevertInterceptor.PauseKeyReleasedForTesting = () => keyReleased;
            RevertInterceptor.ClosePauseMenuForTesting = () => closed++;
            Func<double> priorNow = RewindInvoker.NowUtProviderForTesting;
            RewindInvoker.NowUtProviderForTesting = () => 100.0;
            try
            {
                bool noMarker = why == StaysInFlight.RetryNoMarker || why == StaysInFlight.DiscardNoMarker;
                if (why <= StaysInFlight.RetryNotStarted)
                    RevertInterceptor.RetryHandler(noMarker ? null : marker);
                else
                    RevertInterceptor.DiscardReFlyHandler(noMarker ? null : marker, RevertTarget.Launch);
            }
            finally
            {
                RewindInvoker.NowUtProviderForTesting = priorNow;
            }
            return closed;
        }

        [Fact]
        public void DispatchedDiscard_LeavesThePauseMenuToTheSceneLoad()
        {
            var marker = MakeMarker();
            InstallScenario(marker: marker, rps: new List<RewindPoint>
                { MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId) });
            InstallQuicksaveExistsOverride();
            var caps = WireDiscardSeams();
            int closed = 0;
            RevertInterceptor.PauseMenuOpenForTesting = () => true;
            RevertInterceptor.PauseKeyReleasedForTesting = () => false;
            RevertInterceptor.ClosePauseMenuForTesting = () => closed++;

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            Assert.Equal(1, caps.SceneCalls);
            Assert.Equal(0, closed);
        }

        // Every way out of the two handlers that keeps the player in flight closes the menu.
        [Fact]
        public void EveryEarlyReturnOfRetryAndDiscard_ClosesThePauseMenu()
        {
            string src = SourceScanText.ReadCode(System.IO.Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Rewind", "RevertInterceptor.cs"));
            int retry = src.IndexOf("internal static void RetryHandler(", StringComparison.Ordinal);
            int discard = src.IndexOf("internal static void DiscardReFlyHandler(", StringComparison.Ordinal);
            int end = src.IndexOf("internal static void CancelHandler(", StringComparison.Ordinal);
            Assert.True(retry > 0 && discard > retry && end > discard);
            string[] parts = src.Substring(retry, end - retry).Split(new[] { "return;" }, StringSplitOptions.None);
            int bare = 0;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string line = parts[i].TrimEnd();
                line = line.Substring(line.LastIndexOf('\n') + 1).Trim();
                if (!line.StartsWith("CloseLeftoverPauseMenu(", StringComparison.Ordinal)
                    && !line.StartsWith("StayInFlightAfterFailedDiscard(", StringComparison.Ordinal))
                    bare++;
            }
            // The one bare return follows the test hook that stands in for a started invocation.
            Assert.Equal(1, bare);
            Assert.Equal(14, parts.Length - 1);
            // A discard that ended the session and stays in this flight also keeps the mission's
            // other ships replaying; so does a Retry that did not start.
            int stay = src.IndexOf("private static void StayInFlightAfterFailedDiscard(", StringComparison.Ordinal);
            Assert.True(stay > 0);
            string stayBody = src.Substring(stay, src.IndexOf("\n        }", stay, StringComparison.Ordinal) - stay);
            Assert.Contains("KeepSessionTreeReplaying(marker, null, duringLoad: false", stayBody);
            Assert.Contains("CloseLeftoverPauseMenu(\"Discard Re-Fly failed\"", stayBody);
            Assert.Contains("sessionEnd: \"retry-did-not-start\"", src.Substring(retry, discard - retry));
        }

        // ---------- Interceptor gate ------------------------------------

        [Fact]
        public void Interceptor_NoActiveSession_AllowsStockRevert()
        {
            InstallScenario(marker: null);

            ReFlySessionMarker resolved;
            bool block = RevertInterceptor.ShouldBlock(out resolved);

            Assert.False(block);
            Assert.Null(resolved);
        }

        [Fact]
        public void Interceptor_NoScenario_AllowsStockRevert()
        {
            ReFlySessionMarker resolved;
            bool block = RevertInterceptor.ShouldBlock(out resolved);

            Assert.False(block);
            Assert.Null(resolved);
        }

        [Fact]
        public void Interceptor_ActiveSession_BlocksStockRevert_SpawnsDialog()
        {
            var marker = MakeMarker();
            InstallScenario(marker: marker);

            ReFlySessionMarker dialogMarker = null;
            RevertInterceptor.DialogShowForTesting = m => dialogMarker = m;

            bool result = RevertInterceptor.Prefix();

            Assert.False(result);
            Assert.Same(marker, dialogMarker);
            Assert.Contains(logLines, l =>
                l.Contains("[RevertInterceptor]")
                && l.Contains("blocking stock RevertToLaunch")
                && l.Contains("sess=" + marker.SessionId));
        }

        [Fact]
        public void Dialog_Show_FiresHook_AndLogsShownTag()
        {
            var marker = MakeMarker();

            string hookSession = null;
            ReFlyRevertDialog.ShowHookForTesting = s => hookSession = s;

            ReFlyRevertDialog.Show(marker, () => { }, () => { }, () => { });

            Assert.Equal(marker.SessionId, hookSession);
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Revert dialog shown")
                && l.Contains("sess=" + marker.SessionId));
        }

        [Fact]
        public void Dialog_Show_NullMarker_DoesNotFireHook()
        {
            bool hookFired = false;
            ReFlyRevertDialog.ShowHookForTesting = _ => hookFired = true;

            ReFlyRevertDialog.Show(null, () => { }, () => { }, () => { });

            Assert.False(hookFired);
            Assert.Contains(logLines, l =>
                l.Contains("[RewindUI]") && l.Contains("marker is null"));
        }

        // ---------- Body-copy context variants --------------------------

        [Fact]
        public void Show_LaunchTarget_BodySummarizesEachButton()
        {
            var marker = MakeMarker();
            string capturedBody = null;
            ReFlyRevertDialog.BodyHookForTesting = (_, body) => capturedBody = body;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Launch,
                () => { }, () => { }, () => { });

            Assert.NotNull(capturedBody);
            Assert.Contains("You are in a Re-Fly session", capturedBody);
            Assert.Contains(
                "Retry from Rewind Point: restart this Re-Fly from the split moment in FLIGHT",
                capturedBody);
            Assert.Contains(
                "Discard Re-Fly: abandon this attempt, restore the rewind-point save, and return to the Space Center",
                capturedBody);
            Assert.Contains("You can fly it again later", capturedBody);
            Assert.Contains("Continue Flying: close this dialog and keep flying", capturedBody);
            Assert.Contains("Space Center", capturedBody);
            Assert.DoesNotContain("VAB or SPH", capturedBody);
            Assert.DoesNotContain("Unfinished Flight entry", capturedBody);
            Assert.DoesNotContain("tree's other Rewind Points", capturedBody);
            Assert.DoesNotContain("supersede", capturedBody);
            Assert.DoesNotContain("tombstone", capturedBody);
        }

        [Fact]
        public void Show_LegacyOverload_DefaultsToLaunchBody()
        {
            var marker = MakeMarker();
            string capturedBody = null;
            ReFlyRevertDialog.BodyHookForTesting = (_, body) => capturedBody = body;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, () => { }, () => { }, () => { });

            Assert.NotNull(capturedBody);
            Assert.Contains("Space Center", capturedBody);
        }

        [Fact]
        public void Show_PrelaunchTarget_BodyContainsVABorSPH()
        {
            var marker = MakeMarker();
            string capturedBody = null;
            ReFlyRevertDialog.BodyHookForTesting = (_, body) => capturedBody = body;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Prelaunch,
                () => { }, () => { }, () => { });

            Assert.NotNull(capturedBody);
            Assert.Contains("VAB or SPH", capturedBody);
            Assert.Contains("FLIGHT", capturedBody);
            Assert.Contains(
                "Discard Re-Fly: abandon this attempt, restore the rewind-point save, and return to the VAB or SPH",
                capturedBody);
            Assert.DoesNotContain("Space Center", capturedBody);
        }

        [Fact]
        public void Show_JournalActive_BodyExplainsDiscardUnavailable()
        {
            var marker = MakeMarker();
            var journal = new MergeJournal
            {
                JournalId = "journal_body",
                SessionId = marker.SessionId,
                Phase = MergeJournal.Phases.Begin,
            };
            InstallScenario(marker: marker, journal: journal);

            string capturedBody = null;
            ReFlyRevertDialog.BodyHookForTesting = (_, body) => capturedBody = body;
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Launch,
                () => { }, () => { }, () => { });

            Assert.NotNull(capturedBody);
            Assert.Contains(
                "Discard Re-Fly: unavailable while a merge is in progress",
                capturedBody);
            Assert.Contains("Finish the merge or reload the save", capturedBody);
            Assert.DoesNotContain("return to the Space Center", capturedBody);
        }

        [Fact]
        public void Show_PrelaunchTarget_LogsTargetOnShownLine()
        {
            var marker = MakeMarker();
            ReFlyRevertDialog.ShowHookForTesting = _ => { };

            ReFlyRevertDialog.Show(marker, RevertTarget.Prelaunch,
                () => { }, () => { }, () => { });

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Revert dialog shown")
                && l.Contains("sess=" + marker.SessionId)
                && l.Contains("target=Prelaunch"));
        }

        // ---------- Prelaunch interceptor prefix -------------------------

        [Fact]
        public void Prefix_RevertToPrelaunch_NoActiveSession_ReturnsTrue()
        {
            InstallScenario(marker: null);

            bool result = RevertInterceptor.Prefix(RevertTarget.Prelaunch);

            Assert.True(result);
            Assert.Contains(logLines, l =>
                l.Contains("[RevertInterceptor]")
                && l.Contains("allowing stock RevertToPrelaunch"));
        }

        [Fact]
        public void Prefix_RevertToPrelaunch_ActiveSession_ReturnsFalse_ShowsDialog()
        {
            var marker = MakeMarker();
            InstallScenario(marker: marker);

            ReFlySessionMarker dialogMarker = null;
            RevertInterceptor.DialogShowForTesting = m => dialogMarker = m;

            bool result = RevertInterceptor.Prefix(RevertTarget.Prelaunch);

            Assert.False(result);
            Assert.Same(marker, dialogMarker);
            Assert.Contains(logLines, l =>
                l.Contains("[RevertInterceptor]")
                && l.Contains("blocking stock RevertToPrelaunch")
                && l.Contains("sess=" + marker.SessionId)
                && l.Contains("target=Prelaunch"));
        }

        // ---------- Retry context coverage ------------------------------

        [Fact]
        public void RetryHandler_PrelaunchContext_LogsTarget_StillReinvokesRewind()
        {
            var marker = MakeMarker();
            var rp = MakeRewindPoint(marker.RewindPointId, marker.OriginChildRecordingId);
            var scenario = InstallScenario(marker: marker,
                rps: new List<RewindPoint> { rp });

            RewindPoint capturedRp = null;
            ChildSlot capturedSlot = null;
            RevertInterceptor.RewindInvokeStartForTesting = (r, s) =>
            {
                capturedRp = r;
                capturedSlot = s;
            };

            RevertInterceptor.RetryHandler(marker, RevertTarget.Prelaunch);

            Assert.NotNull(capturedRp);
            Assert.NotNull(capturedSlot);
            Assert.Equal(rp.RewindPointId, capturedRp.RewindPointId);
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("End reason=retry")
                && l.Contains("sess=" + marker.SessionId)
                && l.Contains("target=Prelaunch"));
        }

        [Fact]
        public void CancelHandler_PrelaunchContext_LogsTarget()
        {
            var marker = MakeMarker();
            InstallScenario(marker: marker);

            RevertInterceptor.CancelHandler(marker, RevertTarget.Prelaunch);

            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Revert dialog cancelled")
                && l.Contains("sess=" + marker.SessionId)
                && l.Contains("target=Prelaunch"));
        }

        /// <summary>
        /// Issue #734 reviewer P1 (round 6): the Esc/Revert Discard path
        /// shares MergeDialog.PruneActiveReFlyAttemptOwnedTopology with
        /// the merge-dialog Discard path. When the in-place fork was
        /// attached to a committed tree (no pending tree existed at
        /// marker write) the cleanup must remove the fork from
        /// `committedTree.Recordings`, drop session-authored branch
        /// points (e.g. an in-flight stage separation), reset stale
        /// `tree.ActiveRecordingId`, scrub attempt id refs, and adopt
        /// untagged debris children from session-BPs - not just remove
        /// the fork from the flat CommittedRecordings list. Pre-fix,
        /// the abandoned fork + topology survived as committed mission
        /// history after the RP quicksave reload.
        /// </summary>
        [Fact]
        public void DiscardReFly_InPlaceForkAttachedToCommittedTree_PrunesFullTopology()
        {
            const string treeId = "tree-734-revert-discard";
            const string sessionId = "sess-734-revert-discard";
            const string rpId = "rp_734_revert_discard";
            const string originId = "rec-734-revert-origin";
            const string forkId = "rec-734-revert-fork";
            const string attemptDebrisId = "rec-734-revert-debris";
            const string preSessionBpId = "bp-734-revert-pre";
            const string sessionAuthoredBpId = "bp-734-revert-session";

            // Origin: pre-existing committed mission history.
            var origin = new Recording
            {
                RecordingId = originId,
                TreeId = treeId,
                MergeState = MergeState.Immutable,
                VesselName = "rec_origin",
                ChildBranchPointId = preSessionBpId,
            };
            // Fork: in-place attempt provisional, attached to the
            // committed tree (committed-tree-attach shape).
            var fork = new Recording
            {
                RecordingId = forkId,
                TreeId = treeId,
                MergeState = MergeState.NotCommitted,
                CreatingSessionId = sessionId,
                ProvisionalForRpId = rpId,
                SupersedeTargetId = originId,
                VesselName = "rec_origin",
            };
            // Attempt-authored debris from CreateBreakupChildRecording:
            // ONLY ParentBranchPointId set (production shape - no session
            // tagging, no AddProvisional).
            var attemptDebris = new Recording
            {
                RecordingId = attemptDebrisId,
                TreeId = treeId,
                MergeState = MergeState.NotCommitted,
                ParentBranchPointId = sessionAuthoredBpId,
            };
            var preSessionBp = new BranchPoint
            {
                Id = preSessionBpId,
                UT = 50.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { originId },
                ChildRecordingIds = new List<string>(),
            };
            // Session-authored BP booked DURING the abandoned attempt.
            var sessionAuthoredBp = new BranchPoint
            {
                Id = sessionAuthoredBpId,
                UT = 80.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { forkId },
                ChildRecordingIds = new List<string> { attemptDebrisId },
            };

            var committedTree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = originId,
                ActiveRecordingId = forkId,  // markerSwap pointed it at the fork
            };
            committedTree.AddOrReplaceRecording(origin);
            committedTree.AddOrReplaceRecording(fork);
            committedTree.AddOrReplaceRecording(attemptDebris);
            committedTree.BranchPoints.Add(preSessionBp);
            committedTree.BranchPoints.Add(sessionAuthoredBp);
            RecordingStore.AddCommittedTreeForTesting(committedTree);
            RecordingStore.AddCommittedInternal(origin);
            RecordingStore.AddProvisional(fork);
            // attemptDebris intentionally NOT in CommittedRecordings -
            // production shape (no AddProvisional in CreateBreakupChildRecording).

            var marker = MakeMarker(
                sessionId: sessionId, treeId: treeId, rpId: rpId,
                originId: originId, activeReFlyRecordingId: forkId);
            marker.SupersedeTargetId = originId;
            marker.InPlaceContinuation = true;
            // Pre-session baseline contains ONLY the pre-session BP, so
            // the session-authored one gets pruned.
            marker.PreSessionBranchPointIds = new List<string> { preSessionBpId };

            var rp = MakeRewindPoint(rpId, originId, sessionProvisional: true,
                creatingSessionId: sessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // Fork removed from the flat committed list AND from the
            // committed tree's Recordings dict. Origin survives.
            Assert.DoesNotContain(RecordingStore.CommittedRecordings,
                r => r?.RecordingId == forkId);
            Assert.False(committedTree.Recordings.ContainsKey(forkId));
            Assert.True(committedTree.Recordings.ContainsKey(originId));

            // Attempt-authored debris (untagged, from CreateBreakupChild-
            // Recording) was adopted via the session-BP-descendant walk
            // and removed from the committed tree dict.
            Assert.False(committedTree.Recordings.ContainsKey(attemptDebrisId));

            // Session-authored BP gone, pre-session BP survives intact.
            Assert.DoesNotContain(committedTree.BranchPoints,
                bp => bp.Id == sessionAuthoredBpId);
            Assert.Contains(committedTree.BranchPoints,
                bp => bp.Id == preSessionBpId);

            // Stale ActiveRecordingId reset away from the deleted fork.
            Assert.NotEqual(forkId, committedTree.ActiveRecordingId);
            Assert.Equal(originId, committedTree.ActiveRecordingId);

            // Helper logs the per-call summary so the audit trail makes
            // it clear which path ran on Revert.
            Assert.Contains(logLines, l =>
                l.Contains("[MergeDialog]")
                && l.Contains("PruneActiveReFlyAttemptOwnedTopology")
                && l.Contains("callSite=RevertInterceptor:DiscardReFly")
                && l.Contains("sess=" + sessionId));
        }

        /// <summary>
        /// ESC-DISCARD-REFLY-LEAVES-ATTEMPT-SIDECARS (LAB-10b 2026-10-17_2341, QL-5
        /// 2026-10-15_1601: <c>deletedFiles=0</c>): in an ordinary in-flight session the
        /// committed original and the live clone the rewind point's save loaded share one tree
        /// id, and only the clone holds the attempt. The Esc Discard pruned the committed
        /// original, so no attempt sidecar was deleted and the fork's .prec outlived the
        /// discard. The prune now takes the instance that holds the fork.
        /// </summary>
        [Fact]
        public void PruneAttempt_LiveCloneHoldsTheFork_PrunesTheCloneNotTheCommittedOriginal()
        {
            const string treeId = "tree-live-clone";
            const string sessionId = "sess-live-clone";
            const string rpId = "rp_live_clone";
            const string originId = "rec-live-clone-origin";
            const string forkId = "rec-live-clone-fork";

            var committedOrigin = new Recording
            {
                RecordingId = originId, TreeId = treeId,
                MergeState = MergeState.Immutable, VesselName = "LABX Orbital Lab",
            };
            var committedTree = new RecordingTree
            {
                Id = treeId, TreeName = treeId, RootRecordingId = originId,
                ActiveRecordingId = originId,
            };
            committedTree.AddOrReplaceRecording(committedOrigin);
            RecordingStore.AddCommittedTreeForTesting(committedTree);
            RecordingStore.AddCommittedInternal(committedOrigin);

            var cloneOrigin = new Recording
            {
                RecordingId = originId, TreeId = treeId,
                MergeState = MergeState.Immutable, VesselName = "LABX Orbital Lab",
            };
            var fork = new Recording
            {
                RecordingId = forkId, TreeId = treeId,
                MergeState = MergeState.NotCommitted, CreatingSessionId = sessionId,
                ProvisionalForRpId = rpId, SupersedeTargetId = originId,
                VesselName = "LABX Orbital Lab",
            };
            var liveClone = new RecordingTree
            {
                Id = treeId, TreeName = treeId, RootRecordingId = originId,
                ActiveRecordingId = forkId,
            };
            liveClone.AddOrReplaceRecording(cloneOrigin);
            liveClone.AddOrReplaceRecording(fork);
            RecordingStore.AddProvisional(fork);

            var marker = MakeMarker(
                sessionId: sessionId, treeId: treeId, rpId: rpId,
                originId: originId, activeReFlyRecordingId: forkId);
            marker.SupersedeTargetId = originId;
            marker.InPlaceContinuation = true;

            var summary = MergeDialog.PruneActiveReFlyAttemptOwnedTopology(
                marker, "RevertInterceptor:DiscardReFly", liveClone);

            Assert.Same(liveClone, summary.Tree);
            Assert.Equal(1, summary.DeletedFiles);
            // The clone itself is dropped whole at the Discard's scene exit (FinalizeTreeOnSceneChange
            // suppressed commit); what must not survive it is the fork's sidecars.
            Assert.True(committedTree.Recordings.ContainsKey(originId));
            Assert.Equal(originId, committedTree.ActiveRecordingId);
            Assert.DoesNotContain(RecordingStore.CommittedRecordings, r => r?.RecordingId == forkId);
            Assert.Contains(logLines, l =>
                l.Contains("ResolveReFlyAttemptTree callSite=RevertInterceptor:DiscardReFly") &&
                l.Contains("using the live tree") &&
                l.Contains("fork=" + forkId));
            Assert.Contains(logLines, l =>
                l.Contains("PruneActiveReFlyAttemptOwnedTopology callSite=RevertInterceptor:DiscardReFly") &&
                l.Contains("deletedFiles=1") &&
                // LAB-10b / RF-L4 read `ledgerRowsRemoved=N ` with a token after it.
                System.Text.RegularExpressions.Regex.IsMatch(l, @"ledgerRowsRemoved=[0-9]+ stagedRowsPruned=0"));
        }

        /// <summary>
        /// PR #2140 review: PreSessionBranchPointIds is snapshot from the instance the marker
        /// write found (usually the committed original), while the prune now walks the live
        /// clone. A branch point the clone kept and the original lost reads as session-authored;
        /// its child is committed history and must not be adopted (removed, purged, sidecars
        /// deleted). A genuine NotCommitted attempt child of a session branch point still is.
        /// </summary>
        [Fact]
        public void PruneAttempt_LiveClone_NonBaselineBranchPointChildInCommittedHistory_IsKept()
        {
            const string treeId = "tree-guard";
            const string sessionId = "sess-guard";
            const string rpId = "rp_guard";
            const string originId = "rec-guard-origin";
            const string forkId = "rec-guard-fork";
            const string historyChildId = "rec-guard-history-child";
            const string attemptDebrisId = "rec-guard-attempt-debris";

            var committedOrigin = new Recording
            {
                RecordingId = originId, TreeId = treeId,
                MergeState = MergeState.Immutable, VesselName = "Lab",
            };
            var committedHistoryChild = new Recording
            {
                RecordingId = historyChildId, TreeId = treeId,
                MergeState = MergeState.Immutable, VesselName = "Tender",
            };
            var committedTree = new RecordingTree
            {
                Id = treeId, TreeName = treeId, RootRecordingId = originId,
                ActiveRecordingId = originId,
            };
            committedTree.AddOrReplaceRecording(committedOrigin);
            committedTree.AddOrReplaceRecording(committedHistoryChild);
            RecordingStore.AddCommittedTreeForTesting(committedTree);
            RecordingStore.AddCommittedInternal(committedOrigin);
            RecordingStore.AddCommittedInternal(committedHistoryChild);

            var fork = new Recording
            {
                RecordingId = forkId, TreeId = treeId,
                MergeState = MergeState.NotCommitted, CreatingSessionId = sessionId,
                ProvisionalForRpId = rpId, SupersedeTargetId = originId, VesselName = "Lab",
            };
            var attemptDebris = new Recording
            {
                RecordingId = attemptDebrisId, TreeId = treeId,
                MergeState = MergeState.NotCommitted, ParentBranchPointId = "bp-session",
            };
            var liveClone = new RecordingTree
            {
                Id = treeId, TreeName = treeId, RootRecordingId = originId,
                ActiveRecordingId = forkId,
            };
            liveClone.AddOrReplaceRecording(new Recording
            {
                RecordingId = originId, TreeId = treeId, MergeState = MergeState.Immutable,
            });
            liveClone.AddOrReplaceRecording(new Recording
            {
                RecordingId = historyChildId, TreeId = treeId, MergeState = MergeState.Immutable,
            });
            liveClone.AddOrReplaceRecording(fork);
            liveClone.AddOrReplaceRecording(attemptDebris);
            // The clone kept bp-lost-by-original; the baseline (from the original) lacks it.
            liveClone.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-lost-by-original", UT = 50.0, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { originId },
                ChildRecordingIds = new List<string> { historyChildId },
            });
            liveClone.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-session", UT = 80.0, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { forkId },
                ChildRecordingIds = new List<string> { attemptDebrisId },
            });
            RecordingStore.AddProvisional(fork);

            var marker = MakeMarker(
                sessionId: sessionId, treeId: treeId, rpId: rpId,
                originId: originId, activeReFlyRecordingId: forkId);
            marker.SupersedeTargetId = originId;
            marker.InPlaceContinuation = true;
            marker.PreSessionBranchPointIds = new List<string>();

            Assert.True(MergeDialog.IsCommittedHistoryRecordingId(historyChildId));
            Assert.False(MergeDialog.IsCommittedHistoryRecordingId(forkId));
            Assert.False(MergeDialog.IsCommittedHistoryRecordingId(attemptDebrisId));

            var summary = MergeDialog.PruneActiveReFlyAttemptOwnedTopology(
                marker, "RevertInterceptor:DiscardReFly", liveClone);

            Assert.Same(liveClone, summary.Tree);
            Assert.DoesNotContain(historyChildId, summary.AttemptIds);
            Assert.Contains(forkId, summary.AttemptIds);
            Assert.Contains(attemptDebrisId, summary.AttemptIds);
            Assert.Equal(2, summary.DeletedFiles);
            Assert.Contains(RecordingStore.CommittedRecordings, r => r?.RecordingId == historyChildId);
            Assert.True(committedTree.Recordings.ContainsKey(historyChildId));
            Assert.Contains(logLines, l =>
                l.Contains("[MergeDialog]") &&
                l.Contains("kept rec=" + historyChildId + " out of the attempt discard") &&
                l.Contains("bp=bp-lost-by-original"));
            Assert.Contains(logLines, l => l.Contains("skippedCommittedHistory=1"));
        }

        [Fact]
        public void ResolveReFlyAttemptTree_PrefersTheInstanceThatHoldsTheFork()
        {
            const string treeId = "tree-resolve";
            var committed = new RecordingTree { Id = treeId, TreeName = treeId };
            committed.AddOrReplaceRecording(new Recording { RecordingId = "rec-origin", TreeId = treeId });
            RecordingStore.AddCommittedTreeForTesting(committed);

            var liveWithFork = new RecordingTree { Id = treeId, TreeName = treeId };
            liveWithFork.AddOrReplaceRecording(new Recording { RecordingId = "rec-fork", TreeId = treeId });
            var liveWithoutFork = new RecordingTree { Id = treeId, TreeName = treeId };
            var liveOtherId = new RecordingTree { Id = "tree-other", TreeName = "tree-other" };
            liveOtherId.AddOrReplaceRecording(new Recording { RecordingId = "rec-fork", TreeId = "tree-other" });

            var marker = MakeMarker(treeId: treeId, activeReFlyRecordingId: "rec-fork");

            // Committed original lacks the fork, the live clone holds it: the clone.
            Assert.Same(liveWithFork, MergeDialog.ResolveReFlyAttemptTree(marker, liveWithFork, "t"));
            // Nobody holds the fork: the lookup's answer, as before.
            Assert.Same(committed, MergeDialog.ResolveReFlyAttemptTree(marker, liveWithoutFork, "t"));
            // A live tree under another id never wins.
            Assert.Same(committed, MergeDialog.ResolveReFlyAttemptTree(marker, liveOtherId, "t"));
            // No live tree: the lookup's answer.
            Assert.Same(committed, MergeDialog.ResolveReFlyAttemptTree(marker, null, "t"));

            // Committed-tree-attach shape: the committed tree holds the fork and keeps winning.
            committed.AddOrReplaceRecording(new Recording { RecordingId = "rec-fork", TreeId = treeId });
            Assert.Same(committed, MergeDialog.ResolveReFlyAttemptTree(marker, liveWithFork, "t"));

            // A marker naming no fork keeps the lookup's answer.
            var noFork = MakeMarker(treeId: treeId, activeReFlyRecordingId: null);
            Assert.Same(committed, MergeDialog.ResolveReFlyAttemptTree(noFork, liveWithFork, "t"));
            Assert.Null(MergeDialog.ResolveReFlyAttemptTree(null, liveWithFork, "t"));
        }

        /// <summary>
        /// Tree branch: with the marker's tree registered, PruneActiveReFlyAttemptOwnedTopology
        /// takes its tree branch (not the no-tree fallback) and removes the ledger rows of EVERY
        /// attempt-owned recording, including attempt debris the fallback cannot see (rewind
        /// design section 2.12 Rule 3). A row of the committed origin stays.
        /// </summary>
        [Fact]
        public void DiscardReFly_CommittedTreeBranch_RemovesLedgerRowsOfEveryAttemptRecording()
        {
            const string treeId = "tree-esc-tags";
            const string sessionId = "sess-esc-tags";
            const string rpId = "rp_esc_tags";
            const string originId = "rec-esc-tags-origin";
            const string forkId = "rec-esc-tags-fork";
            const string attemptDebrisId = "rec-esc-tags-debris";
            const string preSessionBpId = "bp-esc-tags-pre";
            const string sessionAuthoredBpId = "bp-esc-tags-session";

            var origin = new Recording
            {
                RecordingId = originId,
                TreeId = treeId,
                MergeState = MergeState.Immutable,
                VesselName = "rec_origin",
                ChildBranchPointId = preSessionBpId,
            };
            var fork = new Recording
            {
                RecordingId = forkId,
                TreeId = treeId,
                MergeState = MergeState.NotCommitted,
                CreatingSessionId = sessionId,
                ProvisionalForRpId = rpId,
                SupersedeTargetId = originId,
                VesselName = "rec_origin",
            };
            var attemptDebris = new Recording
            {
                RecordingId = attemptDebrisId,
                TreeId = treeId,
                MergeState = MergeState.NotCommitted,
                ParentBranchPointId = sessionAuthoredBpId,
            };
            var committedTree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = originId,
                ActiveRecordingId = forkId,
            };
            committedTree.AddOrReplaceRecording(origin);
            committedTree.AddOrReplaceRecording(fork);
            committedTree.AddOrReplaceRecording(attemptDebris);
            committedTree.BranchPoints.Add(new BranchPoint
            {
                Id = preSessionBpId,
                UT = 50.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { originId },
                ChildRecordingIds = new List<string>(),
            });
            committedTree.BranchPoints.Add(new BranchPoint
            {
                Id = sessionAuthoredBpId,
                UT = 80.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { forkId },
                ChildRecordingIds = new List<string> { attemptDebrisId },
            });
            RecordingStore.AddCommittedTreeForTesting(committedTree);
            RecordingStore.AddCommittedInternal(origin);
            RecordingStore.AddProvisional(fork);

            var forkRow = new GameAction
            {
                UT = 90.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 1500f,
                FundsSource = FundsEarningSource.ContractComplete,
                RecordingId = forkId,
            };
            var debrisRow = new GameAction
            {
                UT = 95.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 250f,
                FundsSource = FundsEarningSource.ContractComplete,
                RecordingId = attemptDebrisId,
            };
            var originRow = new GameAction
            {
                UT = 40.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 800f,
                FundsSource = FundsEarningSource.ContractComplete,
                RecordingId = originId,
            };
            Ledger.AddAction(forkRow);
            Ledger.AddAction(debrisRow);
            Ledger.AddAction(originRow);

            var marker = MakeMarker(
                sessionId: sessionId, treeId: treeId, rpId: rpId,
                originId: originId, activeReFlyRecordingId: forkId);
            marker.SupersedeTargetId = originId;
            marker.InPlaceContinuation = true;
            marker.PreSessionBranchPointIds = new List<string> { preSessionBpId };
            var rp = MakeRewindPoint(rpId, originId, sessionProvisional: true,
                creatingSessionId: sessionId);
            InstallScenario(marker: marker, rps: new List<RewindPoint> { rp });
            InstallQuicksaveExistsOverride(true);
            WireDiscardSeams();

            RevertInterceptor.DiscardReFlyHandler(marker, RevertTarget.Launch);

            // The tree branch ran (the fallback warns "no in-memory tree found").
            Assert.DoesNotContain(logLines, l =>
                l.Contains("PruneActiveReFlyAttemptOwnedTopology: no in-memory tree found"));
            Assert.False(committedTree.Recordings.ContainsKey(attemptDebrisId));

            Assert.DoesNotContain(forkRow, Ledger.Actions);
            Assert.DoesNotContain(debrisRow, Ledger.Actions);
            Assert.Contains(originRow, Ledger.Actions);
            Assert.Equal(originId, originRow.RecordingId);
            Assert.Contains(logLines, l => l.Contains("PruneActiveReFlyAttemptOwnedTopology")
                && l.Contains("ledgerRowsRemoved=2"));
        }
    }
}
