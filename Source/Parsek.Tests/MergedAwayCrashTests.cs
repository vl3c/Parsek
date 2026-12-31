using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship Parsek predicted to crash that another ship catches before the crash, in a flight
    /// the player then drops: the crash never happened and nobody died, although no committed
    /// flight says so (todo DOCKED-PARTNER-OF-A-DROPPED-FLIGHT-READS-DELETED, "Left").
    /// </summary>
    [Collection("Sequential")]
    public class MergedAwayCrashTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string TreeId = "tree-merged";
        private const string CoreId = "rec-core";
        private const string StageId = "rec-stage";
        private const uint StagePid = 4242;
        private const string StageGuid = "0123456789abcdef0123456789abcdef";
        private readonly List<string> logLines = new List<string>();

        public MergedAwayCrashTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            KerbalsModule.EnsureTerminalStampObserverInstalled();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording PredictedStage(string id = StageId, string guid = StageGuid, double crashUT = 400.0)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = TreeId, VesselName = "Crewed Stage",
                VesselPersistentId = StagePid, RecordedVesselGuid = guid,
                GhostVisualSnapshot = CrewSnapshot(Jeb),
                ExplicitStartUT = 100.0,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 20000 });
            rec.Points.Add(new TrajectoryPoint { ut = 160.0, bodyName = "Kerbin", altitude = 35000 });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 160.0, endUT = crashUT, bodyName = "Kerbin",
                semiMajorAxis = 500000, eccentricity = 0.3, isPredicted = true,
            });
            rec.StampTerminalState(TerminalState.Destroyed, "test", predicted: true);
            rec.VesselDestroyed = true;
            rec.ExplicitEndUT = crashUT;
            return rec;
        }

        private static ConfigNode CrewSnapshot(params string[] crew)
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            for (int i = 0; i < crew.Length; i++)
                part.AddValue("crew", crew[i]);
            return snapshot;
        }

        private static Recording Core()
        {
            var rec = new Recording
            {
                RecordingId = CoreId, TreeId = TreeId, VesselName = "Core", VesselPersistentId = 5u,
                ExplicitStartUT = 100.0, ExplicitEndUT = 300.0,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 20000 });
            rec.Points.Add(new TrajectoryPoint { ut = 300.0, bodyName = "Kerbin", altitude = 80000 });
            rec.StampTerminalState(TerminalState.Orbiting, "test");
            return rec;
        }

        private static RecordingTree CommitTreeWith(params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = TreeId, TreeName = "Reconcile", RootRecordingId = CoreId, ActiveRecordingId = CoreId,
            };
            foreach (var rec in recs)
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            return tree;
        }

        private static List<GameAction> Rows(GameActionType type, string recordingId)
        {
            var rows = new List<GameAction>();
            foreach (var a in Ledger.Actions)
                if (a.Type == type && a.RecordingId == recordingId)
                    rows.Add(a);
            return rows;
        }

        private static KerbalEndState RowState(string kerbal = Jeb)
        {
            return Rows(GameActionType.KerbalAssignment, StageId).Find(a => a.KerbalName == kerbal).KerbalEndStateField;
        }

        // catches: only predicted touchdowns stamped, so the crash kept its deaths; the crew rows
        // changed on the recording itself (a load from before the dock could not put them back);
        // a fresh action id (a tombstone keys on it)
        [Fact]
        public void CaughtBeforeItsCrash_InADroppedFlight_TheCrewLiveOn_UntilALoadTakesTheDockBack()
        {
            Recording stage = PredictedStage();
            CommitTreeWith(Core(), stage);
            Assert.Equal(KerbalEndState.Dead, RowState());
            string actionId = Rows(GameActionType.KerbalAssignment, StageId)[0].ActionId;
            var calledOff = new List<Recording>();

            Assert.Equal(1, PredictedTouchdownStockFate.NoteMergedAway(
                RecordingStore.CommittedRecordings, StageGuid, 250.0, "couple", "Station", calledOff));
            Assert.Same(stage, Assert.Single(calledOff));
            Assert.True(PredictedTouchdownStockFate.IsMergedAwayCrash(stage));
            Assert.True(double.IsNaN(stage.StockHeldVesselUT));
            Assert.Contains(logLines, l => l.Contains("merged into another ship") && l.Contains("predictedCrashes=1"));

            Assert.Equal(1, LedgerOrchestrator.RefreshMergedAwayCrashCrewRows("test"));
            Assert.Equal(KerbalEndState.Aboard, RowState());
            Assert.Equal(actionId, Assert.Single(Rows(GameActionType.KerbalAssignment, StageId)).ActionId);
            Assert.Equal(0, LedgerOrchestrator.RefreshMergedAwayCrashCrewRows("test"));
            // The committed recording keeps what it was committed with.
            Assert.Equal(TerminalState.Destroyed, stage.TerminalStateValue);
            Assert.True(stage.TerminalPredicted);
            Assert.Equal(KerbalEndState.Dead, stage.CrewEndStates[Jeb]);

            // A load from after the dock changes nothing, one from before it brings the crash back.
            var again = new List<Recording>();
            PredictedTouchdownStockFate.ForgetStockHeldAfterTimeTravel(
                RecordingStore.CommittedRecordings, 260.0, "QuickloadFlight", again);
            Assert.Empty(again);
            PredictedTouchdownStockFate.ForgetStockHeldAfterTimeTravel(
                RecordingStore.CommittedRecordings, 240.0, "StockRevert", again);
            Assert.Same(stage, Assert.Single(again));
            Assert.Equal(1, LedgerOrchestrator.RederiveCrewRows(again, "test"));
            Assert.Equal(KerbalEndState.Dead, RowState());
            Assert.Equal(actionId, Assert.Single(Rows(GameActionType.KerbalAssignment, StageId)).ActionId);
        }

        // catches: the refresh missing from the walk every dropped flight ends in
        [Fact]
        public void EveryWalk_ReadsTheCrewOfACalledOffCrashAgain()
        {
            CommitTreeWith(Core(), PredictedStage());
            PredictedTouchdownStockFate.NoteMergedAway(
                RecordingStore.CommittedRecordings, StageGuid, 250.0, "couple", "Station");
            Assert.Equal(KerbalEndState.Dead, RowState());
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.Equal(KerbalEndState.Aboard, RowState());
        }

        // catches: a kerbal who died in the recorded part of the flight coming back to life
        [Fact]
        public void ADeathTheRecordingCarries_Stays()
        {
            Recording stage = PredictedStage();
            stage.GhostVisualSnapshot = CrewSnapshot(Jeb, "Bill Kerman");
            stage.VesselSnapshot = CrewSnapshot(Jeb);
            CommitTreeWith(Core(), stage);
            Assert.Equal(KerbalEndState.Dead, RowState("Bill Kerman"));
            PredictedTouchdownStockFate.NoteMergedAway(
                RecordingStore.CommittedRecordings, StageGuid, 250.0, "couple", "Station");
            LedgerOrchestrator.RefreshMergedAwayCrashCrewRows("test");
            Assert.Equal(KerbalEndState.Aboard, RowState());
            Assert.Equal(KerbalEndState.Dead, RowState("Bill Kerman"));
        }

        // catches: a confirmed crash, a breakup remnant, a replayed copy, another launch or a
        // recording whose crash is only commit evidence called off
        [Fact]
        public void OnlyThePredictedCrashOfThatVessel_IsCalledOff()
        {
            Recording confirmed = PredictedStage("confirmed");
            confirmed.StampTerminalState(TerminalState.Destroyed, "test", predicted: false);
            Recording remnant = PredictedStage("remnant");
            remnant.TerminalRemnantSurvives = true;
            Recording copy = PredictedStage("copy");
            copy.SpawnedVesselPersistentId = copy.VesselPersistentId + 1;
            Recording other = PredictedStage("other", "fedcba9876543210fedcba9876543210");
            var all = new[] { confirmed, remnant, copy, other };
            Assert.Equal(0, PredictedTouchdownStockFate.NoteMergedAway(all, StageGuid, 250.0, "couple", "Station"));
            Assert.All(all, r => Assert.True(double.IsNaN(r.MergedAwayUT)));
        }

        // catches: the vessel's absence read as stock confirming the crash, before or after its
        // time, and a live flight losing its hold on it
        [Fact]
        public void TheReconciler_ConfirmsNoCrash_ForAVesselAnotherShipTook()
        {
            Recording stage = PredictedStage();
            var recs = new List<Recording> { stage };
            PredictedTouchdownStockFate.NoteMergedAway(recs, StageGuid, 250.0, "couple", "Station");
            foreach (double now in new[] { 260.0, 5000.0 })
            {
                var pass = PredictedCrashReconciler.EvaluatePass(recs, null,
                    r => default(PredictedCrashLiveFacts), now, true, 1.0, new Dictionary<string, double>());
                Assert.Equal(1, pass.Count(PredictedCrashReconcileOutcome.MergedIntoAnotherShip));
                Assert.Empty(pass.Gone);
                Assert.False(pass.NeedsRecheck);
                Assert.Contains("mergedIntoAnotherShip=1",
                    PredictedCrashReconciler.FormatPassSummary(pass, "FLIGHT", now, 0, 0));
            }
            var owned = PredictedCrashReconciler.EvaluatePass(recs, r => true,
                r => default(PredictedCrashLiveFacts), 5000.0, true, 1.0, new Dictionary<string, double>());
            Assert.Equal(1, owned.Count(PredictedCrashReconcileOutcome.OwnedElsewhere));
        }

        // catches: the predicted fall drawn beside the ship that caught the stage, in the scene or
        // on the map, or the flown part of the replay hidden with it
        [Fact]
        public void TheForecastFall_IsNotDrawnBesideTheShipThatCaughtIt()
        {
            Recording stage = PredictedStage();
            Func<Recording, bool> gone = r => false;
            Assert.False(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(stage, 300.0, false, gone));
            stage.MergedAwayUT = 250.0;
            Assert.True(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(stage, 300.0, false, gone));
            Assert.False(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(stage, 120.0, false, gone));
            Assert.False(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(stage, 300.0, true, gone));
            Assert.True(GhostMapPresence.TryDecideMapPresenceMaterializedGate(stage, stage.RecordingId,
                alreadyMaterialized: false, loopMemberInWindow: false,
                liveLaunchMatchedAnchorOfActiveMember: false, out _, out _));
            Assert.False(GhostMapPresence.TryDecideMapPresenceMaterializedGate(stage, stage.RecordingId,
                alreadyMaterialized: false, loopMemberInWindow: true,
                liveLaunchMatchedAnchorOfActiveMember: false, out _, out _));
        }

        // catches: a list row or a hover that still says the ship was destroyed
        [Fact]
        public void NoRowSaysDestroyed()
        {
            Recording stage = PredictedStage();
            CommitTreeWith(Core(), stage);
            RecordingTree tree = RecordingStore.CommittedTrees[0];
            Assert.StartsWith("Destroyed", RecordingsTableFormatters.FormatEndPosition(stage));
            Assert.Equal("Destroyed;Orbiting;Destroyed;Launched;Launched;Orbiting;Destroyed;destroyed", AggregateWords(tree));
            Assert.Equal("Ends destroyed.", TimelineRowHover.LaunchEnd(stage));
            stage.MergedAwayUT = 250.0;
            Assert.True(RecordingChainQueries.EndingWasFlownPast(stage));
            Assert.DoesNotContain("Destroyed", RecordingsTableFormatters.FormatEndPosition(stage));
            Assert.Null(TimelineRowHover.LaunchEnd(stage));
            Assert.Equal("past;Orbiting;;Launched;Launched;Orbiting;not tracked", AggregateWords(tree));
        }

        // The folder row, the Missions rows, the mission's Log and event list, a dropped piece's
        // hover and the Mission Profile's outcome.
        private static string AggregateWords(RecordingTree tree)
        {
            var words = new List<string>();
            RecordingsTableUI.GetGroupStatus(new HashSet<int> { 1 }, RecordingStore.CommittedRecordings, 1000.0,
                out string group, out int _);
            words.Add(group);
            Recording stage = tree.Recordings[StageId];
            string root = tree.RootRecordingId;
            tree.RootRecordingId = StageId;
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            foreach (MissionCompositionNode node in MissionCompositionBuilder.Build(structure))
                words.Add(node.EndEvent);
            foreach (MissionEventRow row in MissionEventDigest.Build(null, tree, null, null, null))
                words.Add(row.Verb);
            words.Add(MissionProfileLineBuilder.DebrisEnding(MissionProfileLineBuilder.DebrisLineTerminal(stage, tree.Recordings)));
            MissionProfile profile = MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Tree = tree, Structure = structure, BodyFacts = RecordingOptimizer.StockBodyFacts,
            });
            foreach (string fact in profile.SummaryFacts)
                words.Add(fact);
            tree.RootRecordingId = root;
            return string.Join(";", words.ToArray());
        }

        // catches: the Mission Profile still calling the crew lost
        [Fact]
        public void TheMissionProfile_TakesTheCrewStateOfNow()
        {
            Recording stage = PredictedStage();
            RecordingTree tree = CommitTreeWith(Core(), stage);
            tree.RootRecordingId = StageId;
            stage.TrackSections.AddRange(new ProfilePiece("path")
                .Sec(SegmentEnvironment.ExoBallistic, 100, 160, alt0: 80000, alt1: 90000).Build().TrackSections);
            Func<string> crewFact = () => MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts,
                CrewEndStateNow = KerbalsModule.CrewEndStateNow,
            }).SummaryFacts.Find(f => f.StartsWith("Crew of Crewed Stage", StringComparison.Ordinal));
            Assert.Equal("Crew of Crewed Stage: " + Jeb + " (lost)", crewFact());
            stage.MergedAwayUT = 250.0;
            Assert.Equal("Crew of Crewed Stage: " + Jeb + " (aboard)", crewFact());
            string window = SourceScanText.StripCSharpComments(System.IO.File.ReadAllText(System.IO.Path.Combine(
                ParsekScenarioOnLoadCharacterizationTests.ParsekSourceRoot(), "UI", "StructureListWindowUI.cs")));
            Assert.Contains("CrewEndStateNow = KerbalsModule.CrewEndStateNow", window);
        }

        // catches: the load putting the stamp away without the crew rows, or before the stamps go,
        // and a stamped or cleared crash that no cached row or list hears of
        [Fact]
        public void ATimeTravelLoad_PutsTheCrewRowsBack()
        {
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine(
                ParsekScenarioOnLoadCharacterizationTests.ParsekSourceRoot(), "Controllers", "ParsekScenario.cs"))
                .Replace("\r\n", "\n");
            int forget = text.IndexOf("PredictedTouchdownStockFate.ForgetStockHeldAfterTimeTravel(", StringComparison.Ordinal);
            int crew = text.IndexOf("LedgerOrchestrator.RederiveCrewRows(crashesAgain", StringComparison.Ordinal);
            Assert.True(forget > 0 && crew > forget);
            int bump = text.IndexOf("RecordingStore.BumpStateVersion();", forget, StringComparison.Ordinal);
            Assert.True(bump > forget && bump < crew);
            int note = text.IndexOf("PredictedTouchdownStockFate.NoteMergedAway(\n", StringComparison.Ordinal);
            int noteBump = text.IndexOf("RecordingStore.BumpStateVersion();", note, StringComparison.Ordinal);
            int noteEnd = text.IndexOf("Merged vessel not noted", note, StringComparison.Ordinal);
            Assert.True(note > 0 && noteBump > note && noteBump < noteEnd);
        }
    }
}
