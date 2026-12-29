using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The recordings' crew is read once per ledger recalculation and shared by its kerbals
    /// walks, and never kept for the next one: snapshots are edited in place (crew swaps,
    /// stand-in reverse maps) with no version number that moves.
    /// </summary>
    [Collection("Sequential")]
    public class SharedCrewNamesTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string StandIn = "Hanley Kerman";
        private const string RecordingId = "rec-shared-crew";

        private readonly List<string> logLines = new List<string>();
        private readonly ConfigNode part;

        public SharedCrewNamesTests()
        {
            // The walk row lines these tests read print only with ledgerTracing on.
            LedgerTrace.ForceEnabledForTesting = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;

            var snapshot = new ConfigNode("VESSEL");
            part = snapshot.AddNode("PART");
            part.AddValue("crew", Jeb);
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = RecordingId,
                VesselName = "Shared Crew",
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = snapshot,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 300.0,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Recovered } },
                CrewEndStatesResolved = true
            });
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = RecordingId,
                KerbalName = Jeb,
                KerbalRole = "Pilot",
                StartUT = 100f,
                EndUT = 300f,
                KerbalEndStateField = KerbalEndState.Recovered,
                Sequence = 1
            });
        }

        public void Dispose()
        {
            LedgerTrace.ForceEnabledForTesting = false;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void SeatStandIn()
        {
            part.RemoveValues("crew");
            part.AddValue("crew", StandIn);
        }

        private static string[] CrewRead() =>
            LedgerOrchestrator.Kerbals.RawRecordingCrewByRecordingId[RecordingId].ToArray();

        [Fact]
        public void TheCrewRecomputeReadsWhatTheLiveWalkRead_AndTheNextRecalculationReadsAgain()
        {
            // Between the live walk and the crew recompute of one recalculation nothing in
            // production edits a snapshot; the test does, to see which reading was used.
            int walksSeen = 0;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (!line.Contains("[KerbalsModule] PrePass summary")) return;
                walksSeen++;
                if (walksSeen == 1) SeatStandIn();
            };
            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);

            Assert.Equal(2, walksSeen);
            Assert.Equal(new[] { Jeb }, CrewRead());

            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);
            Assert.Equal(new[] { StandIn }, CrewRead());
        }

        [Fact]
        public void AWalkOutsideARecalculationReadsTheSnapshotItself()
        {
            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);
            SeatStandIn();
            CrewReservationManager.RecomputeAfterTombstones();
            Assert.Equal(new[] { StandIn }, CrewRead());
        }

        [Fact]
        public void AWalkThatThrows_DropsTheReading()
        {
            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            Assert.Throws<InvalidOperationException>(() => kerbals.ShareCrewNames(() =>
            {
                kerbals.PrePass(new List<GameAction>(), 150.0);
                throw new InvalidOperationException("walk failed");
            }));
            SeatStandIn();
            kerbals.Reset();
            kerbals.PrePass(new List<GameAction>(), 150.0);
            Assert.Equal(new[] { StandIn }, CrewRead());
        }

        [Fact]
        public void TheProjectionModule_SharesTheReading_AndStartsWithNoOtherState()
        {
            // Before the launch, so somebody stands in for Jeb and there is a slot.
            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 50.0);
            KerbalsModule live = LedgerOrchestrator.Kerbals;
            Assert.NotEmpty(live.Slots);
            live.ShareCrewNames(() =>
            {
                live.PrePass(new List<GameAction>(), 150.0);
                SeatStandIn();
                var clone = (KerbalsModule)((IProjectionCloneableModule)live).CreateProjectionClone();
                Assert.Empty(clone.Slots);
                Assert.Empty(clone.Reservations);
                clone.PrePass(new List<GameAction>(), 150.0);
                Assert.Equal(new[] { Jeb }, clone.RawRecordingCrewByRecordingId[RecordingId].ToArray());
            });
        }
    }
}
