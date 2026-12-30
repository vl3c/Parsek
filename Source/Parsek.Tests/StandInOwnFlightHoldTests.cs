using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;
using static Parsek.Tests.RetiredStandInTests;

namespace Parsek.Tests
{
    /// <summary>
    /// STAND-IN-NOT-HELD-FOR-HIS-OWN-FLIGHT (design 9.3 / 9.6): a stand-in is booked for his own
    /// recorded flight exactly like the kerbal he covers, and another stand-in is offered while he
    /// is. The career is the recorder's shape: the crew row names the owner of the seat, and only
    /// the seat record names the stand-in who flew.
    /// </summary>
    [Collection("Sequential")]
    public class StandInOwnFlightHoldTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Hanley = "Hanley Kerman";
        private const string Kirrim = "Kirrim Kerman";
        private const string Zed = "Zed Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly KerbalsModule module = new KerbalsModule();
        private readonly HighLogic priorHighLogic = HighLogic.fetch;

        public StandInOwnFlightHoldTests()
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
            CommittedFutureIndexCache.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            LedgerOrchestrator.SetKerbalsForTesting(module);
        }

        public void Dispose()
        {
            CommittedFutureIndexCache.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KspStatePatcher.ResetForTesting();
            HighLogic.fetch = priorHighLogic;
            PlaybackScopeTracker.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- the career ----------------

        private FakeRoster roster = new FakeRoster(Jeb, Hanley);

        /// <summary>Jeb flew A to UT 480; back before it, Hanley filled in and flew B to 425.</summary>
        private void HanleyFlewB(KerbalEndState end = KerbalEndState.Recovered)
        {
            LoadSlot(module, Jeb, Hanley);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Hanley, end: end);
        }

        /// <summary>One recalculation at <paramref name="nowUT"/> and the roster pass after it.
        /// <paramref name="nextStandIn"/> is the name stock generates when a new one is needed.</summary>
        private void Walk(double nowUT, string nextStandIn = Kirrim, params GameAction[] rows)
        {
            var actions = new List<GameAction>(rows);
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(
                    rec.RecordingId, rec.StartUT, rec.EndUT));
            module.Reset();
            module.PrePass(actions, nowUT);
            foreach (GameAction a in actions)
                module.ProcessAction(a);
            module.PostWalk();
            roster.NextGenerated = nextStandIn;
            module.ApplyToRoster(roster);
            roster.NextGenerated = null;
        }

        private void AssertSeat(string held, double untilUT, string active)
        {
            Assert.True(module.IsReservedNow(held));
            Assert.Equal(untilUT, module.Reservations[held].ReservedUntilUT);
            Assert.True(module.ShouldFilterFromCrewDialog(held));
            Assert.Equal(active, module.GetActiveOccupant(Jeb));
            Assert.False(module.ShouldFilterFromCrewDialog(active));
            Assert.Equal(active, CrewReservationManager.CrewReplacements[Jeb]);
            Assert.Equal(new[] { Jeb }, CrewReservationManager.CrewReplacements.Keys);
            Assert.Equal(new[] { Jeb }, module.Slots.Keys);
        }

        // ---------------- held until his flight ends ----------------

        [Fact]
        public void RewoundToBeforeB_HanleyIsHeldUntilBEnds_AndAnotherStandInIsOffered()
        {
            HanleyFlewB();

            Walk(409);
            AssertSeat(Hanley, 425, Kirrim);
            Assert.Equal(480, module.Reservations[Jeb].ReservedUntilUT);
            Assert.Equal(KerbalReservationKind.ReservedActive, module.GetReservationKind(Hanley));
            Assert.True(module.ShouldBlockDismissal(Hanley));
            StockUiDecoration row = StockUiDecorationQuery.ForAstronautComplex(CommittedFutureIndexCache.Current, 409,
                new[] { new StockUiItem(Hanley, StockUiDecorationQuery.AstronautAvailableTab) },
                StockUiOverlayController.BuildLiveAstronautContext(null), ut => "D").Single();
            Assert.Equal(StockUiDecorationKind.KerbalOnFlight, row.Kind);
            Assert.True(row.Blocked);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Stand-in hold: 'Hanley Kerman' flew recording 'B' in the seat of 'Jebediah Kerman'"));

            Walk(424.9);
            AssertSeat(Hanley, 425, Kirrim);

            // B is over: Hanley fills in again and the unused one is gone.
            Walk(425);
            Assert.False(module.IsReservedNow(Hanley));
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));

            // Jeb is back: retired, as before.
            Walk(480);
            Assert.Contains(Hanley, module.RetiredKerbals);
            Assert.False(module.ShouldBlockDismissal(Hanley));
        }

        [Fact]
        public void OldBuildFlight_StandInAboardTerminatedShip_IsLost_AndTheOwnerIsNot()
        {
            LoadSlot(module, Jeb, Hanley);
            Recording b = Flight("B", 411, 425, Jeb, end: KerbalEndState.Aboard);
            foreach (ConfigNode n in new[] { b.GhostVisualSnapshot, b.VesselSnapshot })
                n.GetNode("PART").SetValue("crew", Hanley);
            var row = new GameAction { UT = 500, Type = GameActionType.VesselTerminated, RecordingId = "B",
                CrewRespawns = false, CrewRespawnSeconds = 7200, LostCrew = Hanley };
            Walk(600, Kirrim, row);
            string state = string.Join(";", module.Reservations.Select(k => k.Key + " perm=" + k.Value.IsPermanent + " until=" + k.Value.ReservedUntilUT));
            Assert.False(module.Reservations.ContainsKey(Jeb) && module.Reservations[Jeb].IsPermanent, state);
            Assert.True(module.Reservations.ContainsKey(Hanley) && module.Reservations[Hanley].IsPermanent, state);
        }

        [Fact]
        public void RewoundTwice_TheSameNamesTakeTheSameSeats()
        {
            HanleyFlewB();
            Walk(409);
            Walk(430);
            Walk(405, Zed);
            AssertSeat(Hanley, 425, Kirrim);
            Assert.Equal(new[] { Hanley, Kirrim }, module.Slots[Jeb].Chain);
            Assert.False(roster.IsCrew(Zed));
        }

        [Fact]
        public void TwoMissionsWithTheSameStandIn_HoldHimUntilTheLaterEnd()
        {
            HanleyFlewB();
            Flight("C", 440, 460, Jeb, flownBy: Hanley);

            Walk(409);
            AssertSeat(Hanley, 460, Kirrim);
            Walk(430);
            AssertSeat(Hanley, 460, Kirrim);
            Walk(460);
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
        }

        [Fact]
        public void TheStandInOfAHeldStandIn_IsHeldForHisOwnFlightToo_InTheSameSlot()
        {
            HanleyFlewB();
            Flight("C", 412, 440, Jeb, flownBy: Kirrim);
            LoadSlot(module, Jeb, Hanley, Kirrim);
            roster = new FakeRoster(Jeb, Hanley, Kirrim);

            Walk(409, Zed);
            AssertSeat(Hanley, 425, Zed);
            AssertSeat(Kirrim, 440, Zed);
            Assert.Equal(new[] { Hanley, Kirrim, Zed }, module.Slots[Jeb].Chain);

            Walk(430);
            AssertSeat(Kirrim, 440, Hanley);
        }

        [Fact]
        public void AStandInOnEva_IsHeldLikeTheOwner()
        {
            // The recording names him only as its EVA kerbal: no seat, no seat record.
            LoadSlot(module, Jeb, Hanley);
            Flight("A", 410, 480, Jeb);
            var eva = new Recording
            {
                RecordingId = "B", VesselName = Hanley, EvaCrewName = Hanley,
                ExplicitStartUT = 411, ExplicitEndUT = 425,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Recovered } }
            };
            RecordingStore.AddRecordingWithTreeForTesting(eva);

            Walk(409);
            AssertSeat(Hanley, 425, Kirrim);
        }

        [Fact]
        public void LeftAboardHisShip_HeIsHeldUntilItIsRecovered()
        {
            HanleyFlewB(KerbalEndState.Aboard);
            Walk(409); // before both flights: his own stand-in is given (design 9.4.1)
            Walk(430);
            AssertSeat(Hanley, double.PositiveInfinity, Kirrim);

            // The recovery row names the owner of the seat; it ends both holds.
            var recovered = new GameAction
            {
                UT = 450, Type = GameActionType.KerbalRecovered, KerbalName = Jeb, RecordingId = "B"
            };
            Walk(449, Kirrim, recovered);
            AssertSeat(Hanley, 450, Kirrim);
            Walk(450, Kirrim, recovered);
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
        }

        [Fact]
        public void AFlightTheOwnerFlewHimself_HoldsNoStandIn()
        {
            LoadSlot(module, Jeb, Hanley);
            Flight("A", 410, 480, Jeb);
            Walk(409);
            Assert.False(module.IsReservedNow(Hanley));
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
        }

        // ---------------- every way the hold is released ----------------

        [Fact]
        public void ADiscardedOrReplacedFlight_HoldsHimNoLonger()
        {
            HanleyFlewB();
            Walk(409);
            Assert.True(module.IsReservedNow(Hanley));

            // Discarded, or superseded by a Re-Fly: the flight has no effective crew row.
            RecordingStore.ResetForTesting();
            Flight("A", 410, 480, Jeb);
            Walk(409);
            Assert.False(module.IsReservedNow(Hanley));
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));
        }

        [Fact]
        public void AStandInWhoDiedInHisFlight_StaysLost_AndTheOwnerKeepsHisSlot()
        {
            HanleyFlewB(KerbalEndState.Dead);
            Walk(409);
            Assert.True(module.Reservations[Hanley].IsPermanent);
            Assert.Equal(480, module.Reservations[Jeb].ReservedUntilUT);
            Assert.False(module.Slots[Jeb].OwnerPermanentlyGone);
            Assert.Equal(Kirrim, module.GetActiveOccupant(Jeb));
            Assert.Equal(new[] { Jeb }, module.Slots.Keys);
            Assert.True(module.ShouldFilterFromCrewDialog(Hanley));
        }

        [Fact]
        public void AStandInWhoDiedInAPieceOfHisShip_ComesBackWithTheRespawn_AndTheOwnerIsNotHeldForIt()
        {
            // The ship's row names Jeb and ends open at the split; the piece's death row names
            // Hanley. The death must close the ship's hold for both of them.
            LoadSlot(module, Jeb, Hanley);
            Flight("A", 410, 480, Jeb);
            Recording ship = Flight("B", 411, 420, Jeb, flownBy: Hanley, end: KerbalEndState.Unknown);
            ship.ChildBranchPointId = "split";
            Recording piece = Flight("B-piece", 420, 425, Jeb, flownBy: Hanley, end: KerbalEndState.Dead);
            piece.TreeId = ship.TreeId;
            piece.ParentBranchPointId = "split";
            piece.CrewDeathRespawns = true;
            piece.CrewDeathRespawnSeconds = 30;

            Walk(409);
            Assert.False(module.Reservations[Hanley].IsPermanent);
            Assert.Equal(455, module.Reservations[Hanley].ReservedUntilUT);
            Assert.Equal(480, module.Reservations[Jeb].ReservedUntilUT);
            Assert.Equal(Kirrim, module.GetActiveOccupant(Jeb));

            Walk(455);
            Assert.Equal(Hanley, module.GetActiveOccupant(Jeb));
            Walk(480);
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
        }

        // ---------------- a ship that carries him ----------------

        [Fact]
        public void ASavedCraftCarryingTheHeldStandIn_GetsTheActiveOne()
        {
            HanleyFlewB();
            Walk(409);
            Assert.Equal(CrewAutoAssignPatch.SlotAction.Swap, CrewAutoAssignPatch.DecideSlotAction(
                Hanley, module, CrewReservationManager.CrewReplacements, out string standIn));
            Assert.Equal(Kirrim, standIn);
            Assert.Equal(CrewAutoAssignPatch.SlotAction.Swap, CrewAutoAssignPatch.DecideSlotAction(
                Jeb, module, CrewReservationManager.CrewReplacements, out standIn));
            Assert.Equal(Kirrim, standIn);

            Walk(425);
            Assert.Equal(CrewAutoAssignPatch.SlotAction.Keep, CrewAutoAssignPatch.DecideSlotAction(
                Hanley, module, CrewReservationManager.CrewReplacements, out _));
        }

        [Theory]
        [InlineData(Jeb, true, Kirrim)]
        [InlineData(Jeb, false, Kirrim)]
        // Put back on the pad by a revert, or launched before the merge that booked him.
        [InlineData(Hanley, true, Kirrim)]
        // Under way he is the crew of the flight: nobody takes his place.
        [InlineData(Hanley, false, null)]
        [InlineData(Kirrim, true, null)]
        [InlineData("Bill Kerman", true, null)]
        public void AShipOnThePad_GivesTheHeldStandInsSeatToTheActiveOne(string seated, bool onPad, string expected)
        {
            HanleyFlewB();
            Walk(409);
            var owners = CrewReservationManager.CrewReplacements;
            Assert.Equal(expected != null, CrewReservationManager.TryResolveSeatSwap(
                seated, owners, module.WithHeldStandIns(owners), onPad, out string standIn));
            Assert.Equal(expected, standIn);
        }

        [Fact]
        public void TheHeldStandInIsReservedInTheLiveShipPasses_AndNeverInTheReplacementMap()
        {
            HanleyFlewB();
            Walk(409);
            var reserved = module.WithHeldStandIns(CrewReservationManager.CrewReplacements);
            Assert.Equal(new[] { Hanley, Jeb }, reserved.Keys.OrderBy(n => n, StringComparer.Ordinal));
            Assert.DoesNotContain(Hanley, CrewReservationManager.CrewReplacements.Keys);

            // A stale EVA vessel of his is removed like the owner's (bug #26), and while he is
            // outside, or in the seat, the seat is his.
            Assert.True(CrewReservationManager.ShouldRemoveEvaVessel(true, Hanley, reserved));
            var eva = new[] { new CrewReservationManager.EvaVesselFacts { Pid = 7, CrewName = Hanley, Loaded = true } };
            HashSet<string> outside = CrewReservationManager.SelectKerbalsKeptOutside(eva, reserved, null, null, 409);
            Assert.Equal(Hanley, module.FindStandInAmong(Jeb, outside));
            Assert.Null(module.FindStandInAmong(Jeb, new HashSet<string> { "Bill Kerman" }));
            Assert.Null(module.FindStandInAmong(Jeb, null));

            Walk(425);
            Assert.Equal(new[] { Jeb },
                module.WithHeldStandIns(CrewReservationManager.CrewReplacements).Keys);
        }

        [Fact]
        public void TheLiveCrewSwap_AsksForTheHeldStandIns()
        {
            var swap = typeof(CrewReservationManager).GetMethod("SwapReservedCrewInFlight");
            Assert.True(ILCallSet.Calls(swap, typeof(KerbalsModule), "WithHeldStandIns"));
            Assert.True(ILCallSet.Calls(swap, typeof(CrewReservationManager), "TryResolveSeatSwap"));
            var orphans = typeof(CrewReservationManager).GetMethod("PlaceOrphanedReplacements",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.True(ILCallSet.Calls(orphans, typeof(KerbalsModule), "FindStandInAmong"));
        }

        // ---------------- one seat ----------------

        [Fact]
        public void OwnerHeldStandInAndActiveOne_CountAsOneSeat()
        {
            HanleyFlewB();
            Walk(409);
            KerbalRoster stock = StockRoster(Jeb, Hanley, Kirrim, "Bill Kerman");
            Assert.Equal(2, StandInSeatCount.AdjustLiveCount(stock, 4));

            // Hanley fills in again (Kirrim is off the roster), then Jeb is back.
            stock = StockRoster(Jeb, Hanley, "Bill Kerman");
            Walk(425);
            Assert.Equal(2, StandInSeatCount.AdjustLiveCount(stock, 3));
            Walk(480);
            Assert.Equal(2, StandInSeatCount.AdjustLiveCount(stock, 3));
        }

        // ---------------- the dismissal ----------------

        [Fact]
        public void ADismissalReachedMidFlight_HoldsHimUntilTheEnd_ThenHeLeaves()
        {
            HanleyFlewB();
            Flight("C", 490, 520, Jeb, flownBy: Hanley);
            Flight("D", 490, 530, Jeb);
            GameAction fired = Row(GameActionType.KerbalDismissal, 500, Hanley);

            Walk(485, Kirrim, fired); // both at home and booked: Kirrim is given
            Walk(510, Kirrim, fired);
            AssertSeat(Hanley, 520, Kirrim);

            Walk(520, Kirrim, fired);
            Assert.True(module.HasLeftChain(Hanley));
            Assert.False(module.IsReservedNow(Hanley));
            Assert.False(module.IsManaged(Hanley));
            // Not home yet: the seat he sits in is still taken.
            Assert.Equal(Hanley, module.FindStandInAmong(Jeb, new HashSet<string> { Hanley }));
        }

        [Fact]
        public void LeftAboardAShipThatNeverComesBack_HisDismissalStillTakesHim()
        {
            // His hold has no end, so the exit is decided without it. One left on a ship is not
            // replaced, and the owner is away on a flight of his own when he goes (design 9.4.1).
            HanleyFlewB(KerbalEndState.Aboard);
            Flight("D", 490, 600, Jeb);
            GameAction fired = Row(GameActionType.KerbalDismissal, 500, Hanley);

            Walk(499, Kirrim, fired);
            Assert.True(module.IsReservedNow(Hanley));
            Assert.Null(module.GetActiveOccupant(Jeb));
            Walk(500, Kirrim, fired);
            Assert.True(module.HasLeftChain(Hanley));
            Assert.False(module.IsReservedNow(Hanley));
            Assert.True(module.IsReservedNow(Jeb));
            Assert.Null(module.GetActiveOccupant(Jeb));
            Assert.False(roster.IsCrew(Kirrim));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Stand-in hold skipped: 'Hanley Kerman' left the chain of 'Jebediah Kerman'"));
        }

        [Fact]
        public void ANewKerbalOfHisName_IsNotHeldForHisFlight()
        {
            HanleyFlewB(KerbalEndState.Aboard);
            Walk(560, Kirrim, Row(GameActionType.KerbalDismissal, 500, Hanley),
                Row(GameActionType.KerbalHire, 550, Hanley));
            Assert.False(module.IsReservedNow(Hanley));
            Assert.False(module.ShouldFilterFromCrewDialog(Hanley));
        }
    }
}
