using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.RetiredStandInTests;

namespace Parsek.Tests
{
    /// <summary>
    /// S4-G4 (design 9.10): nobody stands in for a kerbal who is not on the crew yet. After a rewind
    /// to before his hire he is held for the flights he flies later, but his seat does not exist, so
    /// a stand-in there would be a free hired kerbal (as for a tourist, owner 2026-10-24, and a
    /// rescued kerbal, owner 2026-11-30). From the hire on, ordinary rules.
    /// </summary>
    [Collection("Sequential")]
    public class NotYetHiredKerbalStandInTests : IDisposable
    {
        private const string Wehrner = "Wehrner Kerman";
        private const string Bob = "Bob Kerman";
        private const string Kirrim = "Kirrim Kerman";
        private const string Zed = "Zed Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly KerbalsModule module = new KerbalsModule();
        private FakeRoster roster = new FakeRoster(Bob);

        public NotYetHiredKerbalStandInTests()
        {
            ResetAll();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            LedgerOrchestrator.SetKerbalsForTesting(module);
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
        }

        /// <summary>One recalculation over the whole ledger at <paramref name="nowUT"/> and the
        /// roster pass after it.</summary>
        private void Walk(double? nowUT, params GameAction[] rosterRows)
        {
            var actions = new List<GameAction>(rosterRows);
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(
                    rec.RecordingId, rec.StartUT, rec.EndUT));
            module.Reset();
            module.PrePass(actions, nowUT);
            foreach (GameAction a in actions)
                module.ProcessAction(a);
            module.PostWalk();
            roster.NextGenerated = Kirrim;
            module.ApplyToRoster(roster);
            roster.NextGenerated = null;
        }

        private void AssertNobodyStandsInFor(string name)
        {
            Assert.True(module.IsReservedNow(name));
            Assert.True(module.ShouldFilterFromCrewDialog(name));
            Assert.Null(module.GetActiveOccupant(name));
            Assert.False(roster.IsCrew(Kirrim), "a free kerbal was made for " + name);
            Assert.Empty(CrewReservationManager.CrewReplacements);
        }

        [Fact]
        public void RewoundToBeforeHisHire_NobodyStandsInForHim_FromTheHireOnSomebodyDoes()
        {
            Flight("W", 2000, 3000, Wehrner);
            GameAction hired = Row(GameActionType.KerbalHire, 1000, Wehrner);

            Walk(100, hired);
            AssertNobodyStandsInFor(Wehrner);
            Assert.Empty(module.Slots);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Not hired yet: 'Wehrner Kerman'") && l.Contains("hireUT=1000.0"));
            Assert.Contains(logLines, l => l.Contains("PostWalk summary:") && l.Contains("hireHolds=1"));

            Walk(1000, hired);
            Assert.True(module.IsReservedNow(Wehrner));
            Assert.Equal(Kirrim, module.GetActiveOccupant(Wehrner));
            Assert.True(roster.IsCrew(Kirrim));

            Walk(3000, hired);
            Assert.Equal(Wehrner, module.GetActiveOccupant(Wehrner));
        }

        [Fact]
        public void TheStandInHeHadBeforeTheRewind_IsNotOfferedBeforeTheHire_AndIsTheSameOneAfterIt()
        {
            // A plain rewind keeps the slots of the later timeline in memory.
            Flight("W", 2000, 3000, Wehrner);
            LoadSlot(module, Wehrner, Zed);
            GameAction hired = Row(GameActionType.KerbalHire, 1000, Wehrner);
            roster = new FakeRoster(Bob, Zed);

            Walk(100, hired);
            AssertNobodyStandsInFor(Wehrner);
            Assert.False(roster.IsCrew(Zed));

            Walk(1500, hired);
            Assert.Equal(new[] { Zed }, module.Slots[Wehrner].Chain);
            Assert.Equal(Zed, module.GetActiveOccupant(Wehrner));
            Assert.True(roster.IsCrew(Zed));
        }

        [Fact]
        public void FiredAndHiredAgainLater_HeHasAStandInOnlyWhileHeIsOnTheCrew()
        {
            Flight("F", 2000, 3000, Bob);
            GameAction fired = Row(GameActionType.KerbalDismissal, 500, Bob);
            GameAction hired = Row(GameActionType.KerbalHire, 1000, Bob);

            Walk(700, fired, hired);
            AssertNobodyStandsInFor(Bob);

            // Before the dismissal he is the player's own kerbal, away for a flight.
            Walk(400, fired, hired);
            Assert.Equal(Kirrim, module.GetActiveOccupant(Bob));
        }

        [Fact]
        public void WithNoClockToAsk_HeCountsAsHired_AndKeepsTheStandInHeHas()
        {
            Flight("W", 2000, 3000, Wehrner);
            LoadSlot(module, Wehrner, Kirrim);
            Walk(null, Row(GameActionType.KerbalHire, 1000, Wehrner));
            Assert.Equal(Kirrim, module.GetActiveOccupant(Wehrner));
        }

        [Fact]
        public void ARescuedKerbalsLaterStandIn_IsNotOfferedBeforeTheRescueEnds()
        {
            // The same rule for the kerbal a committed flight rescues, with a slot in memory.
            Recording ship = Flight("ship", 100, 900, Bob);
            Flight("later", 2000, 3000, Bob);
            GameAction rescued = Row(GameActionType.KerbalRescue, 200, Bob);
            rescued.RecordingId = ship.RecordingId;
            LoadSlot(module, Bob, Zed);
            roster = new FakeRoster();

            Walk(50, rescued);
            AssertNobodyStandsInFor(Bob);
            Assert.False(roster.IsCrew(Zed));
            Walk(900, rescued);
            Assert.Equal(Zed, module.GetActiveOccupant(Bob));
        }
    }
}
