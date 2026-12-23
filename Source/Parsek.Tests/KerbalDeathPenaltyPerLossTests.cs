using System;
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

        // Stock kills the kerbals of one explosion in one frame: the store merges the hits into one
        // event, and the count it keeps survives the save.
        [Fact]
        public void HitsMergedIntoOneEvent_AreCountedAndSaved()
        {
            VesselLoss(40.0, 110.0, 100.0);
            VesselLoss(53.0, 100.0, 90.0);
            VesselLoss(53.0, 90.0, 80.0);
            VesselLoss(53.05, 80.0, 70.0);

            var events = GameStateStore.Events.ToList();
            Assert.Equal(2, events.Count);
            Assert.Equal(1, KerbalDeathRepPenalty.HitCount(events[0]));
            Assert.Equal(3, KerbalDeathRepPenalty.HitCount(events[1]));
            Assert.Equal(70.0, events[1].valueAfter);
            var node = new ConfigNode("EVENT");
            events[1].SerializeInto(node);
            Assert.Equal(3, KerbalDeathRepPenalty.HitCount(GameStateEvent.DeserializeFrom(node)));
        }

        [Fact]
        public void OtherMergedReputationEvents_CarryNoCount()
        {
            for (int i = 0; i < 2; i++)
            {
                var e = new GameStateEvent
                {
                    ut = 10.0, eventType = GameStateEventType.ReputationChanged, key = "ContractPenalty",
                    recordingId = "rec_two_cabins", valueBefore = 100.0 - 5 * i, valueAfter = 95.0 - 5 * i,
                };
                GameStateStore.AddEvent(ref e);
            }
            Assert.True(string.IsNullOrEmpty(GameStateStore.Events.Single().detail));
        }

        private static void VesselLoss(double ut, double before, double after, string kerbal = null)
        {
            var e = new GameStateEvent
            {
                ut = ut, eventType = GameStateEventType.ReputationChanged,
                key = KerbalDeathRepPenalty.VesselLossEventKey,
                detail = KerbalDeathRepPenalty.DetailForKilledKerbal(kerbal) ?? "",
                recordingId = "rec_two_cabins", valueBefore = before, valueAfter = after,
            };
            GameStateStore.AddEvent(ref e);
        }

        private static RecordingTree CommittedFlightThatKilled(params string[] kerbals)
        {
            var rec = new Recording
            {
                RecordingId = "rec_two_cabins", VesselName = "Two Cabins", TreeId = "tree_two_cabins",
                VesselPersistentId = 42, MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Destroyed,
                CrewEndStates = kerbals.ToDictionary(k => k, _ => KerbalEndState.Dead),
                CrewEndStatesResolved = true,
            };
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            foreach (string kerbal in kerbals)
                part.AddValue("crew", kerbal);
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
            return tree;
        }

        // Stock reports a kerbal of a ship its Vessel.CheckKill removes twice in one tick
        // (MurderCrew, then Die's own MurderCrew) and charges both reports, 20 for one kerbal
        // (flown 2026-12-22, lane SOI-5). The row must hold what stock took.
        [Fact]
        public void OneKerbalReportedTwiceInOneTick_TheRowHoldsWhatStockCharged()
        {
            RecordingTree tree = CommittedFlightThatKilled("Bill Kerman");
            VesselLoss(53.0, 100.0, 90.0);
            VesselLoss(53.0, 90.0, 80.0);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath);
            Assert.Equal(53.0, row.UT);
            Assert.Equal(20.0, (double)row.NominalPenalty, 3);
        }

        // Bob dies by himself (one report), Bill later with a ship stock removes (two reports of one
        // kerbal). Counted by reports, the later loss alone stood for both and Bob's had no row.
        [Theory]
        [InlineData("Bill Kerman", "Bob Kerman", 2)]
        [InlineData(null, null, 1)] // an older build's events name nobody: counted by reports
        public void OneDeathThenAKerbalReportedTwice_TheReportsAreCountedByTheirNames(
            string twice, string once, int rows)
        {
            RecordingTree tree = CommittedFlightThatKilled("Bill Kerman", "Bob Kerman");
            VesselLoss(30.0, 100.0, 90.0, once);
            VesselLoss(53.0, 90.0, 80.0, twice);
            VesselLoss(53.0, 80.0, 70.0, twice);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            var penalties = Ledger.Actions.Where(a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath).ToList();
            Assert.Equal(rows, penalties.Count);
            Assert.Equal(20.0, (double)penalties.Single(a => a.UT == 53.0).NominalPenalty, 3);
        }

        // The mirror: once every dead kerbal is accounted for, an earlier loss stays out.
        [Fact]
        public void OneDeadKerbalReportedTwice_AnEarlierLossIsStillNotHis()
        {
            RecordingTree tree = CommittedFlightThatKilled("Bill Kerman");
            VesselLoss(30.0, 100.0, 90.0, "Val Kerman");
            VesselLoss(53.0, 90.0, 80.0, "Bill Kerman");
            VesselLoss(53.0, 80.0, 70.0, "Bill Kerman");

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            Assert.Equal(53.0, Assert.Single(Ledger.Actions, a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath).UT);
        }

        [Fact]
        public void TwoKerbalsKilledOneSecondApart_BothPenaltiesAreFiledOnTheFlight()
        {
            RecordingTree tree = CommittedFlightThatKilled("Bill Kerman", "Bob Kerman");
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
