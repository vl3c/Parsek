using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ONE-DEATH-PENALTY-PER-FLIGHT: stock Reputation.OnCrewKilled charges once per killed kerbal, so a flight whose
    /// two kerbals die 1 s apart carries two captured VesselLoss events, and each becomes a row.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalDeathPenaltyPerLossTests : IDisposable
    {
        public KerbalDeathPenaltyPerLossTests() { ResetAll(); KspStatePatcher.SuppressUnityCallsForTesting = true; }

        public void Dispose() { ResetAll(); }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
        }

        private static void VesselLoss(double ut, double before, double after)
        {
            var e = new GameStateEvent
            {
                ut = ut, eventType = GameStateEventType.ReputationChanged,
                key = KerbalDeathRepPenalty.VesselLossEventKey, detail = "",
                recordingId = "rec_two_cabins", valueBefore = before, valueAfter = after,
            };
            GameStateStore.AddEvent(ref e);
        }

        [Fact]
        public void TwoKerbalsKilledOneSecondApart_BothPenaltiesAreFiledOnTheFlight()
        {
            var rec = new Recording
            {
                RecordingId = "rec_two_cabins", VesselName = "Two Cabins", TreeId = "tree_two_cabins",
                VesselPersistentId = 42, MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Destroyed,
                CrewEndStates = new Dictionary<string, KerbalEndState>
                {
                    ["Bill Kerman"] = KerbalEndState.Dead,
                    ["Bob Kerman"] = KerbalEndState.Dead,
                },
                CrewEndStatesResolved = true,
            };
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            part.AddValue("crew", "Bill Kerman");
            part.AddValue("crew", "Bob Kerman");
            rec.GhostVisualSnapshot = snapshot;
            rec.Points.Add(new TrajectoryPoint { ut = 8.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 53.0, bodyName = "Kerbin" });
            var tree = new RecordingTree
            {
                Id = "tree_two_cabins", TreeName = "tree_two_cabins",
                RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId,
            };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            VesselLoss(52.0, 100.0, 90.0);
            VesselLoss(53.0, 90.0, 80.0);
            Assert.Equal(2, GameStateStore.Events.Count());

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            var rows = Ledger.Actions.Where(a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath).ToList();
            Assert.Equal(new[] { 52.0, 53.0 }, rows.Select(r => r.UT).OrderBy(ut => ut));
            Assert.Equal(20.0, (double)rows.Sum(r => r.NominalPenalty), 3);

            // A second commit of the same flight files nothing again.
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            Assert.Equal(2, Ledger.Actions.Count(a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath));
        }
    }
}
