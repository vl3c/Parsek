using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;
using static Parsek.Tests.RetiredStandInTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Design 9.4.1 (owner rulings 2026-12-29): a stand-in is given only to a kerbal who is at home
    /// and booked for a later saved flight, and stays until that kerbal is real again. The days of
    /// the design's table: Jeb launches on day 10, docks with a station on day 12 and stays aboard.
    /// </summary>
    [Collection("Sequential")]
    public class StandInAtHomeRuleTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Hanley = "Hanley Kerman";
        private const string Kirrim = "Kirrim Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly HashSet<string> underWay = new HashSet<string>(StringComparer.Ordinal);
        private readonly HighLogic priorHighLogic = HighLogic.fetch;
        private KerbalsModule module = new KerbalsModule();
        private FakeRoster roster = new FakeRoster(Jeb);

        public StandInAtHomeRuleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.ResetForTesting();
            WarpToTimeRequest.Clear();
            LedgerOrchestrator.SetKerbalsForTesting(module);
            KerbalsModule.CrewUnderWayProviderForTesting = () => underWay;
        }

        public void Dispose()
        {
            WarpToTimeRequest.Clear();
            KerbalsModule.CrewUnderWayProviderForTesting = null;
            KerbalsModule.LiveClockUTProviderForTesting = null;
            LedgerOrchestrator.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KspStatePatcher.ResetForTesting();
            HighLogic.fetch = priorHighLogic;
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- the career, one second to the day times a thousand ----------------

        private static double Day(double day) => day * 1000.0;

        private void JebDocksAndStays() => Flight("jeb", Day(10), Day(12), Jeb, end: KerbalEndState.Aboard);

        private void WalkOnly(double day, bool provisional = false)
        {
            var actions = new List<GameAction>();
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(
                    rec.RecordingId, rec.StartUT, rec.EndUT));
            if (provisional) module.MarkNextWalkProvisional();
            module.Reset();
            module.PrePass(actions, double.IsNaN(day) ? (double?)null : Day(day));
            foreach (GameAction a in actions)
                module.ProcessAction(a);
            module.PostWalk();
        }

        /// <summary>One recalculation on <paramref name="day"/> and the roster pass after it; a new
        /// stand-in is called <paramref name="next"/>.</summary>
        private void Walk(double day, string next = Hanley)
        {
            WalkOnly(day);
            roster.NextGenerated = next;
            module.ApplyToRoster(roster);
            roster.NextGenerated = null;
        }

        private void AssertCovered(string by, string who = Jeb)
        {
            Assert.Equal(by, module.GetActiveOccupant(who));
            Assert.Equal(who, module.FindActiveStandInOwner(by));
            Assert.True(roster.IsCrew(by));
            Assert.False(module.ShouldFilterFromCrewDialog(by));
            Assert.True(module.ShouldFilterFromCrewDialog(who));
            Assert.Equal(by, CrewReservationManager.CrewReplacements[who]);
        }

        private void AssertNobody(string forWhom = Jeb)
        {
            Assert.Null(module.GetActiveOccupant(forWhom));
            Assert.True(module.ShouldFilterFromCrewDialog(forWhom));
            Assert.False(CrewReservationManager.CrewReplacements.ContainsKey(forWhom));
        }

        // ---------------- the table ----------------

        [Fact]
        public void Day13_WithoutARewind_NobodyStandsInForJebOnTheStation()
        {
            JebDocksAndStays();
            underWay.Add(Jeb);
            Walk(13);
            AssertNobody();
            Assert.Empty(module.Slots);
            Assert.False(roster.IsCrew(Hanley));
        }

        [Fact]
        public void Day9_AStandInIsGiven_StaysWhileJebFlies_AndGoesOnDay12()
        {
            JebDocksAndStays();
            Walk(9);
            AssertCovered(Hanley);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Stand-in given: '<new>' for 'Jebediah Kerman'") && l.Contains("givenUT=9000"));

            // Jeb flies as a replay: he stays, and nobody else comes.
            Walk(11, Kirrim);
            AssertCovered(Hanley);
            Assert.False(roster.IsCrew(Kirrim));

            // Day 12: the walk comes before the ship.
            Walk(12);
            AssertCovered(Hanley);

            underWay.Add(Jeb);
            Walk(12);
            AssertNobody();
            Assert.False(roster.IsCrew(Hanley));
            Assert.Contains(logLines, l => l.Contains("Stand-in part over: 'Hanley Kerman'"));
            Walk(13);
            AssertNobody();
        }

        [Fact]
        public void Day11_AfterARewind_NobodyUnlessGivenBefore()
        {
            JebDocksAndStays();
            Walk(11);
            AssertNobody();
            Assert.Empty(module.Slots);

            // Given on day 20 of another pass of the time line: not there on day 11 either.
            Flight("jeb2", Day(40), Day(45), Jeb);
            JebHomeFrom(12.5);
            Walk(20);
            AssertCovered(Hanley);
            Walk(11);
            AssertNobody();
            // Back home between the flights: the same name again.
            Walk(12.5, Kirrim);
            AssertCovered(Hanley);
            Assert.False(roster.IsCrew(Kirrim));
        }

        /// <summary>Jeb comes home on <paramref name="day"/>: his first flight ends recovered.</summary>
        private static void JebHomeFrom(double day)
        {
            Recording rec = RecordingStore.CommittedRecordings.First(r => r.RecordingId == "jeb");
            rec.CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Recovered } };
            rec.ExplicitEndUT = Day(day);
        }

        [Fact]
        public void HomeOnDay20_BookedForDay40_IsAtHomeAndBooked_WithoutARewind()
        {
            Flight("a", Day(10), Day(20), Jeb);
            Flight("b", Day(40), Day(45), Jeb);
            Walk(15);
            AssertNobody();
            // The clock comes to it by itself.
            Assert.Equal(Day(20), module.NextReservationReleaseUT);
            Walk(20);
            AssertCovered(Hanley);
            Assert.Equal(Day(45), module.NextReservationReleaseUT);
            Walk(42);
            AssertCovered(Hanley);
            Walk(45);
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Hanley));
        }

        [Fact]
        public void TwoFlights_OneStandInCoversTheWholeStretch()
        {
            Flight("a", Day(10), Day(20), Jeb);
            Flight("b", Day(40), Day(45), Jeb);
            foreach (double day in new[] { 9.0, 15, 20, 30, 42 })
            {
                Walk(day, day == 9 ? Hanley : Kirrim);
                AssertCovered(Hanley);
            }
            Assert.False(roster.IsCrew(Kirrim));
        }

        [Fact]
        public void PartsOfOneFlight_AreOneAbsence()
        {
            Flight("a", Day(10), Day(11), Jeb);
            Flight("b", Day(11) + 4, Day(12), Jeb);
            Walk(11);
            AssertNobody();
            Assert.Equal(Day(12), module.NextReservationReleaseUT);
        }

        // ---------------- away for other reasons ----------------

        [Fact]
        public void AboardARealShipBetweenTwoFlights_IsAway()
        {
            // Up to the station on day 10 to 12, off it on day 40: on day 20 he sits in the station.
            JebDocksAndStays();
            Flight("down", Day(40), Day(41), Jeb);
            underWay.Add(Jeb);
            Recording first = RecordingStore.CommittedRecordings.First(r => r.RecordingId == "jeb");
            first.CrewEndStates[Jeb] = KerbalEndState.Recovered; // his first hold ends, he is still aboard
            Walk(20);
            AssertNobody();
        }

        [Fact]
        public void TheShipCannotAppear_TheStandInStays()
        {
            JebDocksAndStays();
            Walk(9);
            Walk(12);
            Walk(30);
            AssertCovered(Hanley);
        }

        // ---------------- a death on the saved flight ----------------

        [Fact]
        public void ADeathOnTheSavedFlight_IsCoveredUntilTheFlightIsOver()
        {
            Flight("jeb", Day(10), Day(12), Jeb, end: KerbalEndState.Dead);
            Walk(9);
            AssertCovered(Hanley);
            Walk(11);
            AssertCovered(Hanley);
            Assert.Equal(Day(12), module.NextReservationReleaseUT);
            Walk(12);
            AssertNobody();
            Assert.False(roster.IsCrew(Hanley));
            Assert.True(module.Slots[Jeb].OwnerPermanentlyGone);
        }

        [Fact]
        public void ADeathThatStockRespawns_IsCoveredUntilTheFlightIsOver_AndNotWhileHeIsLost()
        {
            Recording rec = Flight("jeb", Day(10), Day(12), Jeb, end: KerbalEndState.Dead);
            rec.CrewDeathRespawns = true;
            rec.CrewDeathRespawnSeconds = 2000;
            Walk(9);
            AssertCovered(Hanley);
            Walk(12);
            AssertNobody();
            Walk(14);
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
        }

        // ---------------- the stand-in used up ----------------

        [Fact]
        public void AStandInParkedOnAStation_IsNotReplaced()
        {
            JebDocksAndStays();
            Walk(9);
            Flight("hanley", Day(9.2), Day(9.5), Jeb, flownBy: Hanley, end: KerbalEndState.Aboard);
            underWay.Add(Hanley);
            Walk(9.6, Kirrim);
            Assert.Null(module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));
            Assert.True(roster.IsCrew(Hanley));
            // Before his own flight he is at home and booked himself: a stand-in of his own (9.3).
            underWay.Clear();
            Walk(9.1, Kirrim);
            Assert.Equal(Kirrim, module.GetActiveOccupant(Jeb));
            // He flies as a replay: Kirrim stays.
            Walk(9.3);
            Assert.Equal(Kirrim, module.GetActiveOccupant(Jeb));
            // He is real again, and so is his seat: nobody.
            underWay.Add(Hanley);
            Walk(9.6);
            Assert.Null(module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));
        }

        [Fact]
        public void ADeadStandIn_IsNotReplaced()
        {
            JebDocksAndStays();
            Walk(9);
            Flight("hanley", Day(9.2), Day(9.5), Jeb, flownBy: Hanley, end: KerbalEndState.Dead);
            Walk(9.6, Kirrim);
            Assert.Null(module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));
        }

        [Fact]
        public void AStandInWhoFlewAndCameHome_CoversOn_AndRetiresWhenJebIsReal()
        {
            JebDocksAndStays();
            Walk(9);
            Flight("hanley", Day(9.2), Day(9.5), Jeb, flownBy: Hanley);
            Walk(9.6, Kirrim);
            AssertCovered(Hanley);
            Assert.False(roster.IsCrew(Kirrim));
            underWay.Add(Jeb);
            Walk(13);
            AssertNobody();
            Assert.Contains(Hanley, module.RetiredKerbals);
            Assert.True(roster.IsCrew(Hanley));
        }

        // ---------------- an older career ----------------

        [Fact]
        public void AStandInOfAnOlderBuild_StaysUntilHisKerbalIsHome()
        {
            JebDocksAndStays();
            LoadSlot(module, Jeb, Hanley);
            roster = new FakeRoster(Jeb, Hanley);
            underWay.Add(Jeb);
            Walk(13, Kirrim);
            AssertCovered(Hanley);
            Walk(30, Kirrim);
            AssertCovered(Hanley);
            JebHomeFrom(31);
            underWay.Clear();
            Walk(31);
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Hanley));

            // From now on the new rule: he does not come back for the next stay on a station.
            Flight("again", Day(50), Day(51), Jeb, end: KerbalEndState.Aboard);
            underWay.Add(Jeb);
            Walk(52);
            AssertNobody();
        }

        // ---------------- saved, and kept ----------------

        [Fact]
        public void TheDatesAreSaved()
        {
            JebDocksAndStays();
            Walk(9);
            var node = new ConfigNode("PARSEK");
            module.SaveSlots(node);
            module = new KerbalsModule();
            LedgerOrchestrator.SetKerbalsForTesting(module);
            KerbalsModule.CrewUnderWayProviderForTesting = () => underWay;
            module.LoadSlots(node);
            Walk(11, Kirrim);
            AssertCovered(Hanley);
            Assert.Equal(Day(9), module.Slots[Jeb].Marks[Hanley].GivenUT);
            underWay.Add(Jeb);
            Walk(12);
            node = new ConfigNode("PARSEK");
            module.SaveSlots(node);
            module.LoadSlots(node);
            Assert.Equal(Day(12), module.Slots[Jeb].Marks[Hanley].EndedUT);
            Walk(13);
            AssertNobody();
        }

        [Fact]
        public void AReFlyLoad_KeepsWhoWasGiven()
        {
            JebDocksAndStays();
            Walk(9);
            List<KerbalsModule.KerbalSlot> kept = module.CaptureSlots();
            module.LoadSlots(new ConfigNode("PARSEK")); // the rewind point's save knows no stand-in
            Assert.Empty(module.Slots);
            module.RestoreSlots(kept);
            Walk(11, Kirrim);
            AssertCovered(Hanley);

            foreach (LoadKind kind in new[] { LoadKind.ReFlyStart, LoadKind.DiscardReFly })
                Assert.Equal(LoadReconcileAction.Memory,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.KerbalSlots).Action);
        }

        // ---------------- the clock ----------------

        [Fact]
        public void AWalkThatSeesOnlyPartOfTheTimeline_ChangesNoSeat()
        {
            JebDocksAndStays();
            Walk(9);
            RecordingStore.ResetForTesting();
            WalkOnly(9.5, provisional: true);
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
            Assert.True(double.IsNaN(module.Slots[Jeb].Marks[Hanley].EndedUT));
        }

        [Fact]
        public void WithNoClock_NobodyIsGiven_AndWhoIsThereStays()
        {
            JebDocksAndStays();
            Walk(double.NaN);
            AssertNobody();
            Walk(9);
            Walk(double.NaN);
            AssertCovered(Hanley);
        }

        [Fact]
        public void AWarpToADate_IsJudgedOnTheDayItEndsOn()
        {
            // The ledger's own module is handed the pending warp.
            LedgerOrchestrator.ResetForTesting();
            LedgerOrchestrator.Initialize();
            module.WarpPending = LedgerOrchestrator.Kerbals.WarpPending;
            LedgerOrchestrator.SetKerbalsForTesting(module);
            Flight("a", Day(10), Day(12), Jeb);
            Flight("b", Day(40), Day(45), Jeb);
            WarpToTimeRequest.Set(Day(42));
            Walk(9);
            AssertNobody();
            Assert.Empty(module.Slots);
            Assert.False(module.IsCoverRecheckDue());
            // The warp ended without a jump: the next check gives him.
            WarpToTimeRequest.Clear();
            Assert.True(module.IsCoverRecheckDue());
            Walk(9);
            AssertCovered(Hanley);
        }

        // ---------------- aboard a ship a rewind holds back ----------------

        private static ConfigNode HeldStation(string sit, params string[] crew)
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("sit", sit);
            ConfigNode part = ship.AddNode("PART");
            foreach (string name in crew) part.AddValue("crew", name);
            return ship;
        }

        private void HoldBack(ConfigNode ship, double firstUseDay)
        {
            LedgerOrchestrator.ResetForTesting();
            LedgerOrchestrator.Initialize();
            module.CrewOfHeldShips = LedgerOrchestrator.Kerbals.CrewOfHeldShips;
            LedgerOrchestrator.SetKerbalsForTesting(module);
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = new ReFlyHoldEntry { Pid = 42u, FirstClaimUT = Day(firstUseDay) },
                    VesselName = "Station", Snapshot = ship
                }
            }, "test");
        }

        [Theory]
        [InlineData("ORBITING", 9.0, false)]  // on the station: away, hire
        [InlineData("PRELAUNCH", 9.0, true)]  // on the pad: at home
        [InlineData("ORBITING", 13.0, true)]  // the hold is over: the saved flights alone count
        public void AKerbalOnAStationTheRewindHoldsBack_IsAway(string sit, double day, bool covered)
        {
            try
            {
                HoldBack(HeldStation(sit, Jeb), 12);
                Flight("visit", Day(20), Day(22), Jeb, end: KerbalEndState.Aboard);
                Walk(day);
                if (covered) AssertCovered(Hanley);
                else { AssertNobody(); Assert.Empty(module.Slots); }
            }
            finally { RewindVesselHold.ResetForTesting(); }
        }

        [Fact]
        public void AHeldShipIsNotThere_SoItDoesNotEndTheStandIn()
        {
            try
            {
                JebDocksAndStays();
                Walk(9);
                HoldBack(HeldStation("ORBITING", Jeb), 30);
                Walk(13);
                AssertCovered(Hanley);
            }
            finally { RewindVesselHold.ResetForTesting(); }
        }

        [Fact]
        public void ASeatRecordOfAHeldShip_NamesTheStandIn_NotTheOwner()
        {
            ConfigNode ship = HeldStation("ORBITING", Jeb);
            ship.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", Jeb + "|" + Hanley);
            var names = new HashSet<string>();
            KerbalsModule.AddCrewOfHeldShip(names, ship, 100, 50);
            Assert.Equal(new[] { Hanley }, names);
        }

        [Fact]
        public void ALedgerThatCannotBeRead_EndsNobodysPart()
        {
            JebDocksAndStays();
            Walk(9);
            string path = System.IO.Path.GetTempFileName();
            try
            {
                Assert.True(Ledger.SaveToFile(path));
                System.IO.File.WriteAllText(path,
                    System.IO.File.ReadAllText(path).Replace("version = 0", "version = 1"));
                Ledger.LoadFromFile(path);
                Assert.True(Ledger.IsHeldUnreadable);
                RecordingStore.ResetForTesting();
                WalkOnly(11);
                Assert.True(double.IsNaN(module.Slots[Jeb].MarkOf(Hanley).EndedUT));
            }
            finally
            {
                Ledger.ResetForTesting();
                System.IO.File.Delete(path);
            }
        }

        // ---------------- the ship appears ----------------

        [Fact]
        public void WhenHisShipAppears_TheStandInGoes_UnlessAnotherSavedFlightIsAhead()
        {
            double now = Day(12);
            KerbalsModule.LiveClockUTProviderForTesting = () => now;
            JebDocksAndStays();
            Assert.False(module.KeepsStandInWhenShipAppears(Jeb));
            Assert.False(module.IsCoverRecheckDue());
            Walk(9);
            Assert.False(module.KeepsStandInWhenShipAppears(Jeb));
            Assert.True(module.IsCoverRecheckDue());

            module.ClearCoverRecheck();
            Flight("b", Day(40), Day(45), Jeb);
            Walk(9);
            Assert.True(module.KeepsStandInWhenShipAppears(Jeb));
        }

        [Fact]
        public void TheCrewCount_CountsJebAndHisStandInOnce()
        {
            JebDocksAndStays();
            Walk(9);
            var pairs = new List<StandInSeatCount.SeatPair>();
            StandInSeatCount.CollectSeatSharingPairs(
                module.SlotsWithoutLeavers().Values, module.IsReservedNow, _ => true, pairs);
            Assert.Equal(Hanley, Assert.Single(pairs).StandIn);
        }

        [Fact]
        public void ACraftOnThePad_IsNotUnderWay()
        {
            WorldVesselFact Ship(bool onPad, Guid id, params string[] crew)
            {
                var fact = new WorldVesselFact { OnPad = onPad, Id = id };
                fact.Crew.AddRange(crew);
                return fact;
            }
            Guid flown = Guid.NewGuid();
            Assert.Equal(new[] { "Bill", "Val" }, ContractAcceptWorldIndexer.SelectCrewUnderWay(
                new[] { Ship(true, Guid.NewGuid(), "Jeb"), Ship(false, Guid.NewGuid(), "Val"), Ship(false, flown, "Bob") },
                new[] { Ship(false, flown, "Bill") }).OrderBy(n => n));
        }
    }
}
