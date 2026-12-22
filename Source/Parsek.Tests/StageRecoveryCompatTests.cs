using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY: a stage StageRecovery recovers (and pays
    /// for) as KSP deletes it ends Recovered in Parsek, so it is neither offered for Re-Fly
    /// (a second recovery of the re-flown copy paid twice) nor read as a loss of its crew.
    /// Detection by assembly name, the pure note / ending decisions, the stamp, the commit
    /// pairing of StageRecovery's own payment, and the mod-absent identity of the deferred
    /// destruction helpers.
    /// </summary>
    [Collection("Sequential")]
    public class StageRecoveryCompatTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const uint StagePid = 7171u;
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        private static readonly MethodInfo AddRecoveryCost = typeof(LedgerOrchestrator).GetMethod(
            "AddVesselRecoveryCostActions", BindingFlags.NonPublic | BindingFlags.Static);

        public StageRecoveryCompatTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.SuppressCrewEvents = false;
            ResetAll();
            KerbalsModule.EnsureTerminalStampObserverInstalled();
        }

        public void Dispose()
        {
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            ResetAll();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            InFlightRecoveryRequest.ResetForTesting();
            RecoveryPayoutContextStore.ResetForTesting();
            LedgerRecoveryFundsPairing.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
        }

        private static ConfigNode CrewedStageSnapshot()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            var pod = snapshot.AddNode("PART");
            pod.AddValue("persistentId", "100");
            pod.AddValue("crew", Jeb);
            return snapshot;
        }

        // A crewed stage of the live tree, separated at UT 1000 and left behind; KSP deletes it
        // (StageRecovery recovers it) at UT 1240.
        private static Recording CrewedStage()
        {
            var rec = new Recording
            {
                RecordingId = "rec-sr-stage",
                TreeId = "tree-sr",
                VesselName = "Booster",
                VesselPersistentId = StagePid,
                VesselSnapshot = CrewedStageSnapshot(),
                ExplicitStartUT = 1000.0,
                ParentBranchPointId = "bp-sep",
                MergeState = MergeState.Immutable,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 1000.0, bodyName = "Kerbin", altitude = 30000 });
            rec.Points.Add(new TrajectoryPoint { ut = 1240.0, bodyName = "Kerbin", altitude = 24000 });
            return rec;
        }

        private static StageRecoveryCompat.Note NoteFor(uint pid, double ut, params string[] crew)
        {
            return new StageRecoveryCompat.Note
            {
                VesselPid = pid,
                LaunchGuid = "aaaabbbbccccddddeeeeffff22223333",
                VesselName = "Booster",
                RecoveryUT = ut,
                Crew = crew == null ? null : new List<string>(crew),
            };
        }

        // ============================================================ detection

        [Fact]
        public void Detection_ByAssemblyName()
        {
            Assert.True(StageRecoveryCompat.ContainsStageRecoveryAssembly(
                new[] { "Assembly-CSharp", "Parsek", "StageRecovery" }));
            Assert.True(StageRecoveryCompat.ContainsStageRecoveryAssembly(new[] { "stagerecovery" }));
            Assert.False(StageRecoveryCompat.ContainsStageRecoveryAssembly(
                new[] { "Assembly-CSharp", "Parsek", "RecoveryController", "FMRS", "StageRecoveryPlus" }));
            Assert.False(StageRecoveryCompat.ContainsStageRecoveryAssembly(new string[0]));
            Assert.False(StageRecoveryCompat.ContainsStageRecoveryAssembly(new string[] { null, "" }));
            Assert.False(StageRecoveryCompat.ContainsStageRecoveryAssembly(null));
        }

        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        [InlineData(false, false, false, false)]
        public void ShouldNoteRecovery_NeedsFlightMemberAndMod(
            bool inFlight, bool member, bool loaded, bool expected)
        {
            Assert.Equal(expected, StageRecoveryCompat.ShouldNoteRecovery(inFlight, member, loaded));
        }

        // ============================================================ ending decision

        [Fact]
        public void DecideEnding_EveryBranch()
        {
            var note = NoteFor(StagePid, 1240.0, Jeb);
            Assert.Equal(StageRecoveryCompat.EndingDecision.NoNote,
                StageRecoveryCompat.DecideEnding(null, StagePid, 1240.0, false, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.OtherVessel,
                StageRecoveryCompat.DecideEnding(note, StagePid + 1, 1240.0, false, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.NotThisDestruction,
                StageRecoveryCompat.DecideEnding(note, StagePid, 1245.0, false, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.NotThisDestruction,
                StageRecoveryCompat.DecideEnding(note, StagePid, double.NaN, false, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.NotThisDestruction,
                StageRecoveryCompat.DecideEnding(NoteFor(StagePid, double.NaN), StagePid, 1240.0, false, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.PhantomCrashOverride,
                StageRecoveryCompat.DecideEnding(note, StagePid, 1240.0, true, false));
            Assert.Equal(StageRecoveryCompat.EndingDecision.DisassembledOverride,
                StageRecoveryCompat.DecideEnding(note, StagePid, 1240.0, false, true));
            Assert.Equal(StageRecoveryCompat.EndingDecision.EndRecovered,
                StageRecoveryCompat.DecideEnding(note, StagePid, 1240.0, false, false));
            // the deletion follows the recovery in the same frame, or a tick later
            Assert.Equal(StageRecoveryCompat.EndingDecision.EndRecovered,
                StageRecoveryCompat.DecideEnding(note, StagePid, 1240.0 + StageRecoveryCompat.RecoveryToDestroyToleranceSeconds, false, false));
        }

        [Fact]
        public void LogNotApplied_OneLineOnlyForARefusedNote()
        {
            var note = NoteFor(StagePid, 1240.0);
            StageRecoveryCompat.LogNotApplied(StageRecoveryCompat.EndingDecision.NoNote, null, StagePid, 1240.0, "r");
            StageRecoveryCompat.LogNotApplied(StageRecoveryCompat.EndingDecision.EndRecovered, note, StagePid, 1240.0, "r");
            Assert.DoesNotContain(logLines, l => l.Contains("[StageRecoveryCompat]"));

            StageRecoveryCompat.LogNotApplied(StageRecoveryCompat.EndingDecision.NotThisDestruction, note, StagePid, 1300.0, "rec-x");
            Assert.Contains(logLines, l => l.Contains("[StageRecoveryCompat]")
                && l.Contains("recovery note not applied") && l.Contains("rec=rec-x")
                && l.Contains("destroyUT=1300.0") && l.Contains("noteUT=1240.0")
                && l.Contains("reason=NotThisDestruction"));
        }

        // ============================================================ the stamp

        [Fact]
        public void ApplyStageRecoveredEnding_EndsRecovered_CrewRecovered_NoReFlyShape()
        {
            Recording rec = CrewedStage();
            Assert.True(UnfinishedFlightClassifier.IsUnfinishedFlightCandidateShape(WithDestroyed(CrewedStage())));

            ParsekFlight.ApplyStageRecoveredEnding(rec, NoteFor(StagePid, 1240.0, Jeb), "test");
            KerbalsModule.PopulateCrewEndStates(rec);

            Assert.Equal(TerminalState.Recovered, rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.False(rec.VesselDestroyed);
            Assert.Equal(1240.0, rec.ExplicitEndUT);
            Assert.Null(rec.VesselSnapshot);
            Assert.NotNull(rec.GhostVisualSnapshot);
            Assert.Equal(new List<string> { Jeb }, rec.RecoveredCrewNames);
            Assert.Equal(KerbalEndState.Recovered, rec.CrewEndStates[Jeb]);
            // a Recovered ending spawns nothing and offers no Re-Fly of the stage
            Assert.False(GhostPlaybackLogic.IsSpawnableTerminal(TerminalState.Recovered));
            Assert.False(UnfinishedFlightClassifier.IsUnfinishedFlightCandidateShape(rec));
            Assert.Contains(logLines, l => l.Contains("[StageRecoveryCompat]")
                && l.Contains("Stage recovered by StageRecovery") && l.Contains("rec=rec-sr-stage")
                && l.Contains("terminal <none> -> Recovered") && l.Contains("endUT=1240.0")
                && l.Contains("crew=1") && l.Contains("context=test"));
        }

        [Fact]
        public void ApplyStageRecoveredEnding_EventCrewStrippedByStageRecovery_ReadsTheRecordingsCrew()
        {
            // StageRecovery's RecoveryItem.RecoverKerbals takes the kerbals out of the stage's
            // protoVessel before it fires onVesselRecovered: the note's crew list is empty.
            Recording rec = CrewedStage();

            ParsekFlight.ApplyStageRecoveredEnding(rec, NoteFor(StagePid, 1240.0), "test");
            KerbalsModule.PopulateCrewEndStates(rec);

            Assert.Equal(TerminalState.Recovered, rec.TerminalStateValue);
            Assert.Equal(new List<string> { Jeb }, rec.RecoveredCrewNames);
            Assert.Equal(KerbalEndState.Recovered, rec.CrewEndStates[Jeb]);
            Assert.Contains(logLines, l => l.Contains("[StageRecoveryCompat]")
                && l.Contains("Stage recovered by StageRecovery") && l.Contains("rec=rec-sr-stage")
                && l.Contains("crew=1 crewSource=end-snapshot eventCrew=0"));
        }

        [Fact]
        public void ApplyStageRecoveredEnding_NoEndSnapshot_ReadsTheStartSnapshotsCrew()
        {
            Recording rec = CrewedStage();
            rec.GhostVisualSnapshot = rec.VesselSnapshot;
            rec.VesselSnapshot = null;

            ParsekFlight.ApplyStageRecoveredEnding(rec, NoteFor(StagePid, 1240.0), "test");

            Assert.Equal(new List<string> { Jeb }, rec.RecoveredCrewNames);
            Assert.Contains(logLines, l => l.Contains("Stage recovered by StageRecovery")
                && l.Contains("crew=1 crewSource=start-snapshot eventCrew=0"));
        }

        [Fact]
        public void ResolveRecoveredCrew_EveryBranch()
        {
            ConfigNode end = CrewedStageSnapshot();
            var start = new ConfigNode("VESSEL");
            start.AddNode("PART").AddValue("crew", "Bill Kerman");
            string source;

            // a non-empty event list is the answer
            Assert.Equal(new List<string> { "Val Kerman" }, StageRecoveryCompat.ResolveRecoveredCrew(
                new List<string> { "Val Kerman" }, end, start, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceLive, source);

            // empty or unread event list: the end snapshot, then the start snapshot
            Assert.Equal(new List<string> { Jeb }, StageRecoveryCompat.ResolveRecoveredCrew(
                new List<string>(), end, start, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceEndSnapshot, source);
            Assert.Equal(new List<string> { Jeb }, StageRecoveryCompat.ResolveRecoveredCrew(
                null, end, start, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceEndSnapshot, source);
            Assert.Equal(new List<string> { "Bill Kerman" }, StageRecoveryCompat.ResolveRecoveredCrew(
                new List<string>(), null, start, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceStartSnapshot, source);

            // an uncrewed end snapshot is an uncrewed stage
            Assert.Empty(StageRecoveryCompat.ResolveRecoveredCrew(
                new List<string>(), new ConfigNode("VESSEL"), start, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceEndSnapshot, source);

            // nothing to read: the event list as it was
            Assert.Empty(StageRecoveryCompat.ResolveRecoveredCrew(new List<string>(), null, null, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceLive, source);
            Assert.Null(StageRecoveryCompat.ResolveRecoveredCrew(null, null, null, out source));
            Assert.Equal(StageRecoveryCompat.CrewSourceNone, source);
        }

        [Fact]
        public void ApplyStageRecoveredEnding_KeepsAnExistingGhostSnapshot()
        {
            Recording rec = CrewedStage();
            var ghost = new ConfigNode("VESSEL");
            ghost.AddValue("marker", "ghost");
            rec.GhostVisualSnapshot = ghost;

            ParsekFlight.ApplyStageRecoveredEnding(rec, NoteFor(StagePid, 1240.0), "test");

            Assert.Same(ghost, rec.GhostVisualSnapshot);
            Assert.Equal(TerminalState.Recovered, rec.TerminalStateValue);
        }

        [Fact]
        public void ApplyStageRecoveredEnding_NullArguments_NoOp()
        {
            Recording rec = CrewedStage();
            ParsekFlight.ApplyStageRecoveredEnding(rec, null, "test");
            ParsekFlight.ApplyStageRecoveredEnding(null, NoteFor(StagePid, 1240.0), "test");
            Assert.Null(rec.TerminalStateValue);
            Assert.NotNull(rec.VesselSnapshot);
        }

        private static Recording WithDestroyed(Recording rec)
        {
            rec.StampTerminalState(TerminalState.Destroyed, "test");
            return rec;
        }

        // ============================================================ the commit pairing

        // StageRecovery pays through Funding.AddFunds(..., VesselRecovery) with no vessel name
        // on the event. With the stage ended Recovered at that UT, the commit pairs the payment
        // as the stage's own recovery row (no unexplained income, nothing paid twice); with the
        // old Destroyed ending nothing pairs.
        [Fact]
        public void Commit_StageRecoveryPayment_PairsWithTheRecoveredStage()
        {
            Assert.NotNull(AddRecoveryCost);
            Recording stage = CrewedStage();
            ParsekFlight.ApplyStageRecoveredEnding(stage, NoteFor(StagePid, 1240.0, Jeb), "test");
            AddFundsEvent(1240.0, 20000.0, 26500.0, null);

            var rows = new List<GameAction>();
            AddRecoveryCost.Invoke(null, new object[] { rows, stage.RecordingId, 1240.0, stage });

            Assert.Single(rows);
            Assert.Equal(GameActionType.FundsEarning, rows[0].Type);
            Assert.Equal(FundsEarningSource.Recovery, rows[0].FundsSource);
            Assert.Equal(6500.0, rows[0].FundsAwarded, 3);
            Assert.Equal(stage.RecordingId, rows[0].RecordingId);
        }

        [Fact]
        public void Commit_DestroyedStage_PairsNothing()
        {
            Recording stage = WithDestroyed(CrewedStage());
            AddFundsEvent(1240.0, 20000.0, 26500.0, null);

            var rows = new List<GameAction>();
            AddRecoveryCost.Invoke(null, new object[] { rows, stage.RecordingId, 1240.0, stage });

            Assert.Empty(rows);
        }

        private static void AddFundsEvent(double ut, double before, double after, string detail)
        {
            var e = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                detail = detail,
                valueBefore = before,
                valueAfter = after,
            };
            GameStateStore.AddEvent(ref e);
        }

        // ============================================================ mod-absent identity

        // Without StageRecovery no note exists and stageRecovered is false: the deferred
        // destruction helpers answer exactly what they answered before the flag existed.
        [Theory]
        // (isPhantomCrash, disassembled, other) -> the pre-change answers
        [InlineData(false, false, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        public void DeferredDestructionHelpers_WithoutAStageRecovery_AreUnchanged(
            bool phantom, bool disassembled, bool other)
        {
            bool overridden = phantom || disassembled;
            Assert.Equal(!overridden && other,
                ParsekFlight.ShouldApplyFinalizationCacheOnDeferredDestruction(phantom, disassembled, false, other));
            Assert.Equal(!overridden && !other,
                ParsekFlight.ShouldApplyTerminalDestructionOnDeferredDestruction(phantom, disassembled, false, other));
            // a stage StageRecovery recovered gets neither the predicted fall nor a Destroyed stamp
            Assert.False(ParsekFlight.ShouldApplyFinalizationCacheOnDeferredDestruction(phantom, disassembled, true, other));
            Assert.False(ParsekFlight.ShouldApplyTerminalDestructionOnDeferredDestruction(phantom, disassembled, true, other));
        }

        // The wiring: the deferred destruction check decides from the note before the cache and
        // the Destroyed stamp and hands the verdict to both; the recovery handler notes only
        // player-side recoveries in FLIGHT; the mod is read only for a live-tree background
        // member, after the membership test.
        [Fact]
        public void Wiring_DeferredCheckAndRecoveryHandler()
        {
            string dir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            string terminal = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekFlight.TerminalEvents.cs")));
            int decide = terminal.IndexOf("StageRecoveryCompat.DecideEnding(", StringComparison.Ordinal);
            int cache = terminal.IndexOf("isPhantomCrash, pending.disassembled, stageRecovered, backgroundRecorder != null", StringComparison.Ordinal);
            int stamp = terminal.IndexOf("isPhantomCrash, pending.disassembled, stageRecovered, cacheApplied", StringComparison.Ordinal);
            Assert.True(decide > 0, "DecideEnding call missing");
            Assert.True(cache > decide, "finalization cache helper must read stageRecovered after the decision");
            Assert.True(stamp > cache, "destruction stamp helper must read stageRecovered after the cache");

            int member = terminal.IndexOf("activeTree.BackgroundMap.ContainsKey(vesselPid)", StringComparison.Ordinal);
            int loaded = terminal.IndexOf("StageRecoveryCompat.IsStageRecoveryLoaded()", StringComparison.Ordinal);
            Assert.True(member > 0 && loaded > member, "the mod must be read only after the membership test");

            string lifecycle = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekScenario.VesselLifecycle.cs")));
            int gate = lifecycle.IndexOf(
                "if (!GameStateRecorder.SuppressCrewEvents && HighLogic.LoadedScene == GameScenes.FLIGHT)",
                StringComparison.Ordinal);
            int note = lifecycle.IndexOf("NoteStageRecoveryOfBackgroundVessel(", StringComparison.Ordinal);
            Assert.True(gate > 0 && note > gate, "the recovery handler must note only in FLIGHT, player-side");
        }
    }
}
