using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BACKGROUND-DEATH-NO-PENALTY-ROW: a crewed ship of the flight crashes while the player
    /// flies another one. The capture tags stock's reputation loss with the ship being flown; the
    /// row belongs to the ship the kerbal died on, or a Re-Fly that saves him keeps the loss.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalDeathOnAnotherShipTests : IDisposable
    {
        private const string Flown = "rec_drone";
        private const string Lander = "rec_lander";
        private readonly GameStateRecorder recorder;

        public KerbalDeathOnAnotherShipTests()
        {
            ResetAll();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateRecorder.TagResolverForTesting = () => Flown;
            recorder = new GameStateRecorder();
        }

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

        // Stock ProtoCrewMember.Die: the roster status changes, then the reputation is charged.
        private void StockKills(string kerbal, double ut, double before, double after,
            ProtoCrewMember.RosterStatus was = ProtoCrewMember.RosterStatus.Assigned)
        {
            recorder.RecordCrewStatusChange(kerbal, ProtoCrewMember.KerbalType.Crew,
                was, ProtoCrewMember.RosterStatus.Dead, () => ut);
            Charge(ut, before, after, recorder.TakeReputationEventDetail("VesselLoss", ut));
        }

        private static void Charge(double ut, double before, double after, string detail)
        {
            var e = new GameStateEvent
            {
                ut = ut, eventType = GameStateEventType.ReputationChanged, key = "VesselLoss",
                detail = detail, valueBefore = before, valueAfter = after,
            };
            GameStateRecorder.Emit(ref e, "ReputationChanged");
        }

        private static Recording Ship(string id, uint pid, double endUT, TerminalState ending,
            string kerbal, KerbalEndState kerbalEnd)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "tree_two_ships", VesselPersistentId = pid,
                MergeState = MergeState.Immutable, TerminalStateValue = ending, CrewEndStatesResolved = true,
                CrewEndStates = kerbal == null
                    ? null : new Dictionary<string, KerbalEndState> { { kerbal, kerbalEnd } },
                GhostVisualSnapshot = new ConfigNode("VESSEL"),
            };
            ConfigNode part = rec.GhostVisualSnapshot.AddNode("PART");
            if (kerbal != null) part.AddValue("crew", kerbal);
            rec.Points.Add(new TrajectoryPoint { ut = 8.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin" });
            return rec;
        }

        private static RecordingTree Tree(params Recording[] ships)
        {
            var tree = new RecordingTree
            {
                Id = "tree_two_ships", TreeName = "tree_two_ships",
                RootRecordingId = Flown, ActiveRecordingId = Flown,
            };
            foreach (Recording rec in ships) tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static RecordingTree Commit(RecordingTree tree)
        {
            foreach (Recording rec in tree.Recordings.Values) RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            return tree;
        }

        private static List<GameAction> DeathRows() => PenaltyRows(Ledger.Actions);

        private static List<GameAction> PenaltyRows(IEnumerable<GameAction> actions) => actions
            .Where(a => a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath)
            .OrderBy(a => a.UT).ToList();

        // What the timeline replays after a rewind, once the clock is back at ut.
        private static double ReplayedReputation(double start, double ut)
        {
            var modules = new RecalculationModuleSet();
            var rep = new ReputationModule();
            modules.Register(rep, RecalculationModuleSet.ModuleTier.SecondTier);
            var actions = new List<GameAction>
            {
                new GameAction { UT = 0.0, Type = GameActionType.ReputationInitial, InitialReputation = (float)start },
            };
            foreach (GameAction row in DeathRows())
            {
                actions.Add(new GameAction
                {
                    UT = row.UT, Type = row.Type, RecordingId = row.RecordingId,
                    RepPenaltySource = row.RepPenaltySource, NominalPenalty = row.NominalPenalty,
                });
            }
            RecalculationEngine.Recalculate(modules, actions, ut);
            return rep.GetRunningRep();
        }

        [Fact]
        public void LanderCrashesWhileTheDroneIsFlown_ItsLossIsFiledOnTheLander()
        {
            StockKills("Bill Kerman", 53.0, 100.0, 90.0);
            Assert.Equal(Flown, GameStateStore.Events
                .Single(e => e.eventType == GameStateEventType.ReputationChanged).recordingId);

            Commit(Tree(
                Ship(Flown, 1, 200.0, TerminalState.Orbiting, null, KerbalEndState.Unknown),
                Ship(Lander, 2, 53.0, TerminalState.Destroyed, "Bill Kerman", KerbalEndState.Dead)));

            GameAction row = Assert.Single(DeathRows());
            Assert.Equal(Lander, row.RecordingId);
            Assert.Equal(53.0, row.UT);
            // The replay charges what stock charged, when stock charged it.
            Assert.Equal(100.0, ReplayedReputation(100.0, 52.0), 3);
            Assert.Equal(90.0, ReplayedReputation(100.0, 54.0), 3);
            // A Re-Fly of the lander that saves him takes the row back with his death.
            GameAction death;
            Assert.True(TombstoneEligibility.TryPairBundledRepPenalty(row,
                Ledger.Actions.Where(a => a.RecordingId == Lander).ToList(), out death));
            Assert.Equal("Bill Kerman", death.KerbalName);
        }

        // The mirror: the flown ship loses its own kerbal later in the same flight.
        [Fact]
        public void BothShipsLoseAKerbal_EachHoldsItsOwnLoss()
        {
            StockKills("Bill Kerman", 53.0, 100.0, 90.0);
            StockKills("Val Kerman", 80.0, 90.0, 81.0);

            Commit(Tree(
                Ship(Flown, 1, 80.0, TerminalState.Destroyed, "Val Kerman", KerbalEndState.Dead),
                Ship(Lander, 2, 53.0, TerminalState.Destroyed, "Bill Kerman", KerbalEndState.Dead)));

            List<GameAction> rows = DeathRows();
            Assert.Equal(new[] { Lander, Flown }, rows.Select(r => r.RecordingId));
            Assert.Equal(new[] { 10.0, 9.0 }, rows.Select(r => Math.Round((double)r.NominalPenalty, 3)));
        }

        // Stock's Vessel.CheckKill reports the kerbal of a ship it removes twice; the second
        // report is a Dead -> Dead status change, which records no status event.
        [Fact]
        public void KerbalOfAShipStockRemovesUnderWarp_BothReportsGoToHisShip()
        {
            StockKills("Bill Kerman", 53.0, 100.0, 90.0);
            StockKills("Bill Kerman", 53.0, 90.0, 80.0, ProtoCrewMember.RosterStatus.Dead);

            Commit(Tree(
                Ship(Flown, 1, 200.0, TerminalState.Orbiting, null, KerbalEndState.Unknown),
                Ship(Lander, 2, 53.0, TerminalState.Destroyed, "Bill Kerman", KerbalEndState.Dead)));

            GameAction row = Assert.Single(DeathRows());
            Assert.Equal(Lander, row.RecordingId);
            Assert.Equal(20.0, (double)row.NominalPenalty, 3);
        }

        // The merge check reads the rows before the commit files them: both must agree, and the
        // preview must leave the store alone.
        [Fact]
        public void MergePreview_ShowsTheRowTheCommitFiles()
        {
            StockKills("Bill Kerman", 53.0, 100.0, 90.0);
            RecordingTree tree = Tree(
                Ship(Flown, 1, 200.0, TerminalState.Orbiting, null, KerbalEndState.Unknown),
                Ship(Lander, 2, 53.0, TerminalState.Destroyed, "Bill Kerman", KerbalEndState.Dead));

            GameAction preview = Assert.Single(
                PenaltyRows(LedgerOrchestrator.BuildTreeCommitRowsPreview(tree).Rows));
            Assert.Equal(Lander, preview.RecordingId);
            Assert.Equal(Flown, GameStateStore.Events
                .Single(e => e.eventType == GameStateEventType.ReputationChanged).recordingId);

            Commit(tree);
            GameAction filed = Assert.Single(DeathRows());
            Assert.Equal(preview.RecordingId, filed.RecordingId);
            Assert.Equal(preview.NominalPenalty, filed.NominalPenalty);
        }

        // A kerbal of a ship outside the flight, and an event an older build captured (no name):
        // the tag stays, and the flown ship, which lost nobody, files no row.
        [Theory]
        [InlineData("crew=Bob Kerman")]
        [InlineData(null)]
        public void LossOfNoShipOfTheFlight_StaysWhereItWas(string detail)
        {
            Charge(53.0, 100.0, 90.0, detail);

            Commit(Tree(
                Ship(Flown, 1, 200.0, TerminalState.Orbiting, null, KerbalEndState.Unknown),
                Ship(Lander, 2, 53.0, TerminalState.Destroyed, "Bill Kerman", KerbalEndState.Dead)));

            Assert.Empty(DeathRows());
        }

        [Fact]
        public void KilledKerbal_IsTakenByHisOwnLossOnly()
        {
            recorder.RecordCrewStatusChange("Bill Kerman", ProtoCrewMember.KerbalType.Crew,
                ProtoCrewMember.RosterStatus.Assigned, ProtoCrewMember.RosterStatus.Dead, () => 53.0);
            Assert.Null(recorder.TakeReputationEventDetail("ContractPenalty", 53.0));
            Assert.Null(recorder.TakeReputationEventDetail("VesselLoss", 60.0));
            Assert.Null(recorder.TakeReputationEventDetail("VesselLoss", 53.0));
            recorder.RecordCrewStatusChange("Bill Kerman", ProtoCrewMember.KerbalType.Crew,
                ProtoCrewMember.RosterStatus.Dead, ProtoCrewMember.RosterStatus.Dead, () => 61.0);
            Assert.Equal("crew=Bill Kerman", recorder.TakeReputationEventDetail("VesselLoss", 61.0));
        }

        [Fact]
        public void MergedHits_NameEveryKerbalOnceAndSurviveTheSave()
        {
            StockKills("Bill Kerman", 53.0, 100.0, 90.0);
            StockKills("Bob Kerman", 53.0, 90.0, 80.0);
            StockKills("Bill Kerman", 53.0, 80.0, 70.0, ProtoCrewMember.RosterStatus.Dead);

            GameStateEvent e = GameStateStore.Events
                .Single(x => x.eventType == GameStateEventType.ReputationChanged);
            var node = new ConfigNode("EVENT");
            e.SerializeInto(node);
            GameStateEvent back = GameStateEvent.DeserializeFrom(node);
            Assert.Equal(3, KerbalDeathRepPenalty.HitCount(back));
            Assert.Equal(new[] { "Bill Kerman", "Bob Kerman" }, KerbalDeathRepPenalty.KilledCrew(back));
            Assert.Null(KerbalDeathRepPenalty.DetailForKilledKerbal("Bill;Kerman"));
        }

        // An earlier attempt's ship stays in the tree with the same kerbal dead: the loss is the
        // attempt's whose end it is. A ship that had not begun yet cannot have lost him.
        [Fact]
        public void KerbalDeadOnTwoAttempts_TheOneThatEndedAtTheLossTakesIt()
        {
            var loss = new GameStateEvent
            {
                ut = 90.0, eventType = GameStateEventType.ReputationChanged, key = "VesselLoss",
                detail = "crew=Bill Kerman", recordingId = Flown, valueBefore = 90.0, valueAfter = 80.0,
            };
            var ships = new List<KerbalDeathRepPenalty.ShipCrewDeaths>
            {
                Deaths("old_attempt", 8.0, 53.0), Deaths("new_attempt", 20.0, 90.0), Deaths("later", 91.0, 91.5),
            };
            Assert.Equal("new_attempt", KerbalDeathRepPenalty.FindShipOfTheDead(loss, ships));
            // The flown ship lost him itself: nothing moves.
            ships.Add(Deaths(Flown, 8.0, 300.0));
            Assert.Null(KerbalDeathRepPenalty.FindShipOfTheDead(loss, ships));
        }

        private static KerbalDeathRepPenalty.ShipCrewDeaths Deaths(string id, double start, double end) =>
            new KerbalDeathRepPenalty.ShipCrewDeaths
            {
                RecordingId = id, StartUT = start, EndUT = end, DeadCrew = new[] { "Bill Kerman" },
            };
    }
}
