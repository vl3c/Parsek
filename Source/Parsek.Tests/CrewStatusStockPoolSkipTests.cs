using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo GAMESTATE-STORE-GROWS-PER-REWIND-CYCLE (lane RFF-8 `2026-11-30_1451`): stock
    /// generates fresh Unowned kerbals for every tourism / rescue contract OFFER and flips
    /// each one Available -> Assigned. Every rewind + Warp to time regenerates the offers,
    /// and each flip was stored as a CrewStatusChanged event no consumer ever reads, so the
    /// store grew with every cycle. The cells drive the recorder's real capture core.
    /// </summary>
    [Collection("Sequential")]
    public class CrewStatusStockPoolSkipTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CrewStatusStockPoolSkipTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
        }

        public void Dispose()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            GameStateStore.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static int CrewStatusEventCount() =>
            GameStateStore.Events.Count(e => e.eventType == GameStateEventType.CrewStatusChanged);

        [Fact]
        public void OfferKerbalsRegeneratedEveryCycle_AddNoEvents()
        {
            var recorder = new GameStateRecorder();
            int before = GameStateStore.Events.Count;

            // Ten rewind + forward cycles; each regenerates a batch of offer kerbals with
            // fresh random names, plus the same name coming back (stock reuses names).
            for (int cycle = 0; cycle < 10; cycle++)
            {
                double ut = 151140.02 + cycle * 0.02;
                for (int k = 0; k < 6; k++)
                {
                    bool stored = recorder.RecordCrewStatusChange(
                        "Offer" + cycle + "x" + k + " Kerman", ProtoCrewMember.KerbalType.Unowned,
                        ProtoCrewMember.RosterStatus.Available, ProtoCrewMember.RosterStatus.Assigned,
                        () => ut);
                    Assert.False(stored);
                }
                Assert.False(recorder.RecordCrewStatusChange(
                    "Peggy Kerman", ProtoCrewMember.KerbalType.Unowned,
                    ProtoCrewMember.RosterStatus.Available, ProtoCrewMember.RosterStatus.Assigned,
                    () => ut + 1.0));
            }

            Assert.Equal(before, GameStateStore.Events.Count);
            Assert.Equal(0, CrewStatusEventCount());
            // One rate-limited summary, never one line per kerbal.
            Assert.Single(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("Skipped CrewStatusChanged for stock-pool kerbal"));
            Assert.DoesNotContain(logLines, l => l.Contains("Game state: CrewStatusChanged"));
        }

        [Fact]
        public void ApplicantStatusChange_AddsNoEvent()
        {
            var recorder = new GameStateRecorder();
            Assert.False(recorder.RecordCrewStatusChange(
                "Applicant Kerman", ProtoCrewMember.KerbalType.Applicant,
                ProtoCrewMember.RosterStatus.Available, ProtoCrewMember.RosterStatus.Assigned,
                () => 10.0));
            Assert.Equal(0, CrewStatusEventCount());
        }

        [Theory]
        [InlineData(ProtoCrewMember.KerbalType.Crew)]
        [InlineData(ProtoCrewMember.KerbalType.Tourist)]
        public void CrewAndAcceptedTouristStatusChange_IsStillRecorded(ProtoCrewMember.KerbalType type)
        {
            var recorder = new GameStateRecorder();
            Assert.True(recorder.RecordCrewStatusChange(
                "Jebediah Kerman", type,
                ProtoCrewMember.RosterStatus.Assigned, ProtoCrewMember.RosterStatus.Dead,
                () => 500.0));

            Assert.Equal(1, CrewStatusEventCount());
            var e = GameStateStore.Events.Single(x => x.eventType == GameStateEventType.CrewStatusChanged);
            Assert.Equal("Jebediah Kerman", e.key);
            Assert.Equal(500.0, e.ut);
            Assert.Equal("from=Assigned;to=Dead", e.detail);
            // The harness crew-loss lanes (CL-2, KD-1) anchor on this line.
            Assert.Contains(logLines, l => l.Contains("Game state: CrewStatusChanged 'Jebediah Kerman' Assigned"));
        }

        // catches: a status that flips and flips back within 0.1 s of game time leaving either
        // event behind, or the debounce swallowing a real later change or an unrelated kerbal.
        [Theory]
        [InlineData(500.05, "Jebediah Kerman", ProtoCrewMember.RosterStatus.Available, 0)]
        [InlineData(500.2, "Jebediah Kerman", ProtoCrewMember.RosterStatus.Available, 2)]
        [InlineData(500.05, "Bill Kerman", ProtoCrewMember.RosterStatus.Available, 2)]
        [InlineData(500.05, "Jebediah Kerman", ProtoCrewMember.RosterStatus.Dead, 2)]
        public void StatusBounceWithinTheDebounceWindow_RemovesBothEvents(
            double secondUt, string secondName, ProtoCrewMember.RosterStatus secondTo, int eventsLeft)
        {
            var recorder = new GameStateRecorder();
            Assert.True(recorder.RecordCrewStatusChange(
                "Jebediah Kerman", ProtoCrewMember.KerbalType.Crew,
                ProtoCrewMember.RosterStatus.Available, ProtoCrewMember.RosterStatus.Assigned,
                () => 500.0));
            Assert.Equal(1, CrewStatusEventCount());

            bool stored = recorder.RecordCrewStatusChange(
                secondName, ProtoCrewMember.KerbalType.Crew,
                ProtoCrewMember.RosterStatus.Assigned, secondTo, () => secondUt);

            Assert.Equal(eventsLeft > 0, stored);
            Assert.Equal(eventsLeft, CrewStatusEventCount());
        }

        [Theory]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, true)]
        [InlineData(ProtoCrewMember.KerbalType.Applicant, true)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, false)]
        [InlineData(ProtoCrewMember.KerbalType.Tourist, false)]
        public void IsStockRandomPoolKerbal_TruthTable(ProtoCrewMember.KerbalType type, bool expected)
        {
            Assert.Equal(expected, GameStateRecorder.IsStockRandomPoolKerbal(type));
        }
    }
}
