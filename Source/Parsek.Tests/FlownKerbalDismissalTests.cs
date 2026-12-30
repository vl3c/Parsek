using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-29 (design 9.12): a kerbal who flew a saved flight can be fired once he
    /// is home and no saved flight still ahead of the clock needs him. The dismissal stays on the
    /// timeline on its date; a rewind to before it has him back, and a flight that carries him past
    /// the date makes it wait until he is home. Jeb flew A from 1000 to 2000 and was fired at 2700.
    /// </summary>
    [Collection("Sequential")]
    public class FlownKerbalDismissalTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Debwig = "Debwig Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly KerbalsModule module = new KerbalsModule();
        private readonly HighLogic priorHighLogic = HighLogic.fetch;

        public FlownKerbalDismissalTests()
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

        private static readonly GameAction Fired = RetiredStandInTests.Row(GameActionType.KerbalDismissal, 2700, Jeb);

        private static Recording Flight(string id, double startUT, double endUT,
            KerbalEndState end = KerbalEndState.Recovered, string seat = Jeb, string flownBy = null)
            => RetiredStandInTests.Flight(id, startUT, endUT, seat, flownBy, end);

        /// <summary>The clock reaches <paramref name="nowUT"/>: a recalculation over every committed
        /// flight and the given rows, then its dismissal pass over the live roster.</summary>
        private void At(double nowUT, params GameAction[] rows)
        {
            foreach (GameAction row in rows)
                if (!Ledger.Actions.Contains(row)) Ledger.AddAction(row);
            CommittedFutureIndexCache.NowUtProviderForTesting = () => nowUT;
            var actions = new List<GameAction>(rows);
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(
                    rec.RecordingId, rec.StartUT, rec.EndUT));
            module.Reset();
            module.PrePass(actions, nowUT);
            foreach (GameAction a in actions)
                module.ProcessAction(a);
            module.PostWalk();
            typeof(LedgerOrchestrator).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "ApplyReachedCommittedDismissals")
                .Invoke(null, new object[] { new List<GameAction>(rows), module });
        }

        private static ProtoCrewMember.KerbalType TypeOf(KerbalRoster roster, string name) => roster[name].type;

        private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        private static ProtoVessel ShipCarrying(ProtoCrewMember kerbal)
        {
            var part = Blank<ProtoPartSnapshot>();
            part.protoModuleCrew = new List<ProtoCrewMember> { kerbal };
            var ship = Blank<ProtoVessel>();
            ship.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
            return ship;
        }

        private StockUiDecoration AstronautRow(string name, double nowUT)
        {
            return StockUiDecorationQuery.ForAstronautComplex(CommittedFutureIndexCache.Current, nowUT,
                new[] { new StockUiItem(name, StockUiDecorationQuery.AstronautAvailableTab) },
                StockUiOverlayController.BuildLiveAstronautContext(null), ut => "D").Single();
        }

        // ---------------- when he may be fired ----------------

        // catches: the kerbal who once flew and can never be fired again (review S4-G3).
        [Fact]
        public void HomeAndNotNeeded_HeCanBeFired()
        {
            Flight("A", 1000, 2000);
            RetiredStandInTests.StockRoster(Jeb);

            At(500);
            Assert.True(module.ShouldBlockDismissal(Jeb));      // his flight is ahead
            At(1500);
            Assert.True(module.ShouldBlockDismissal(Jeb));      // he is on it
            Assert.StartsWith("Reserved by timeline", KerbalDismissalPatch.DescribeDismissalRefusal(module, Jeb));
            At(2000);
            Assert.False(module.ShouldBlockDismissal(Jeb));
            Assert.Null(KerbalDismissalPatch.DescribeDismissalRefusal(module, Jeb));
            StockUiDecoration row = AstronautRow(Jeb, 2000);
            Assert.False(row.Blocked);
            Assert.False(row.Marked);
        }

        [Fact]
        public void OneOfTwoFlightsStillAhead_HeCannotBeFired()
        {
            Flight("A", 1000, 2000);
            Flight("B", 4000, 5000);

            At(2500);
            Assert.True(module.ShouldBlockDismissal(Jeb));
            At(5000);
            Assert.False(module.ShouldBlockDismissal(Jeb));
        }

        [Fact]
        public void AboardAShip_HeCannotBeFired()
        {
            // His hold is over, but a ship on hand carries him.
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 2000);
            HighLogic.CurrentGame.flightState.protoVessels.Add(ShipCarrying(roster[Jeb]));

            At(2500);
            Assert.False(module.IsReservedNow(Jeb));
            Assert.True(module.ShouldBlockDismissal(Jeb));

            HighLogic.CurrentGame.flightState.protoVessels.Clear();
            Assert.False(module.ShouldBlockDismissal(Jeb));
        }

        [Fact]
        public void StillAboardWhereHisFlightLeftHim_HeCannotBeFired_UntilHeIsRecovered()
        {
            Flight("A", 1000, 2000, KerbalEndState.Aboard).TerminalStateValue = TerminalState.Orbiting;

            At(2500);
            Assert.True(module.ShouldBlockDismissal(Jeb));

            At(2600, new GameAction
            {
                UT = 2600, Type = GameActionType.KerbalRecovered, KerbalName = Jeb, RecordingId = "A", ActionId = "home"
            });
            Assert.False(module.ShouldBlockDismissal(Jeb));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LostInAFlight_HeCannotBeFired_UntilHeIsBack(bool respawns)
        {
            Recording rec = Flight("A", 1000, 2000, KerbalEndState.Dead);
            rec.CrewDeathRespawns = respawns;
            rec.CrewDeathRespawnSeconds = respawns ? 600 : double.NaN;

            At(2500);
            Assert.True(module.ShouldBlockDismissal(Jeb));
            At(2600);
            Assert.Equal(!respawns, module.ShouldBlockDismissal(Jeb));
        }

        [Fact]
        public void ACoveredOwner_IsFiredLikeAnyOther_AndHisStandInsStayRetired()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb, Debwig);
            RetiredStandInTests.LoadSlot(module, Jeb, Debwig);
            Flight("A", 1000, 2000);
            Flight("B", 1100, 1200, flownBy: Debwig);

            At(1500);
            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.True(module.ShouldBlockDismissal(Debwig));
            At(2500);
            Assert.False(module.ShouldBlockDismissal(Jeb));

            At(2700, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
            Assert.Contains(Debwig, module.RetiredKerbals);
            // Nobody stands in for a kerbal who left, and the retired one costs no place.
            Assert.Null(module.FindActiveStandInOwner(Debwig));
            Assert.Equal(0, StandInSeatCount.AdjustLiveCount(roster, 1));
        }

        // ---------------- (a), (b): the rewind ----------------

        [Fact]
        public void RewoundToBeforeTheDismissal_HeIsThereAgain_AndLeavesOnItsDate()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 2000);

            At(2600, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));
            Assert.True(module.ShouldFilterFromCrewDialog(Jeb));
            Assert.StartsWith("Dismissed on", KerbalDismissalPatch.DescribeDismissalRefusal(module, Jeb));
            Assert.Equal(StockUiDecorationKind.KerbalDismissal, AstronautRow(Jeb, 2600).Kind);

            At(2700, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        [Fact]
        public void RewoundToBeforeHisFlight_HisSeatIsCoveredUntilHeIsBack_ThenHeLeavesOnItsDate()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            RetiredStandInTests.LoadSlot(module, Jeb, Debwig);
            var crew = new RetiredStandInTests.FakeRoster(Jeb, Debwig);
            Flight("A", 1000, 2000);

            At(500, Fired);
            Assert.True(module.IsReservedNow(Jeb));
            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));

            At(2000, Fired);
            module.ApplyToRoster(crew);
            Assert.False(module.IsReservedNow(Jeb));
            Assert.False(crew.IsCrew(Debwig));
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));

            At(2700, Fired);
            module.ApplyToRoster(crew);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
            Assert.Empty(crew.RecreateRequests);
            Assert.False(crew.IsCrew(Debwig));
        }

        // ---------------- (c): a flight carries him past the date ----------------

        // catches: the date firing him while a replayed flight still has him.
        [Fact]
        public void AFlightThatCarriesHimPastTheDate_MakesTheDismissalWaitUntilHeIsHome()
        {
            // The Re-Fly of A ended at 3500; the player then rewound to before it.
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 3500);

            foreach (double ut in new[] { 2600.0, 2700.0, 3499.0 })
            {
                At(ut, Fired);
                Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));
                Assert.True(module.ShouldFilterFromCrewDialog(Jeb));
                Assert.True(module.ShouldBlockDismissal(Jeb));
            }
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Committed dismissal reached but '" + Jeb + "'") && l.Contains("he leaves after it"));

            At(3500, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        [Fact]
        public void AFlightThatEndedWithHimAboard_MakesTheDismissalWaitForHisRecovery()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 3500, KerbalEndState.Aboard).TerminalStateValue = TerminalState.Orbiting;
            At(4000, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));

            var home = new GameAction
            {
                UT = 4500, Type = GameActionType.KerbalRecovered, KerbalName = Jeb, RecordingId = "A", ActionId = "home"
            };
            At(4500, Fired, home);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        [Fact]
        public void ADismissalReachedWhileAShipCarriesHim_Waits()
        {
            // The live Re-Fly itself: nothing is saved yet, and the roster status lags after a load.
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 2000);
            HighLogic.CurrentGame.flightState.protoVessels.Add(ShipCarrying(roster[Jeb]));

            At(2700, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));

            HighLogic.CurrentGame.flightState.protoVessels.Clear();
            At(2701, Fired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        [Fact]
        public void HiredAgainLater_AFlightAfterThatHireDoesNotDelayTheDismissal()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 2000);
            Flight("B", 5500, 6000);
            GameAction hired = RetiredStandInTests.Row(GameActionType.KerbalHire, 5000, Jeb);

            At(2600, Fired, hired);
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));
            At(2700, Fired, hired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        [Fact]
        public void HiredAgainLater_TheFlightHeIsStillOnDoesDelayIt()
        {
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            Flight("A", 1000, 3500);
            Flight("B", 5500, 6000);
            GameAction hired = RetiredStandInTests.Row(GameActionType.KerbalHire, 5000, Jeb);

            At(2700, Fired, hired);
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, TypeOf(roster, Jeb));
            At(3500, Fired, hired);
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, TypeOf(roster, Jeb));
        }

        // ---------------- the Kerbals window (S4-G6) ----------------

        private KerbalsPresentation.RosterRowSet Window(params string[] crew)
        {
            return KerbalsWindowUI.BuildViewModel(
                crew.Select(n => new KerbalsPresentation.RosterKerbal { Name = n, Trait = "Pilot" }).ToList(),
                module.SlotsWithoutLeavers(), module.ActiveReservations, module.GetRetiredKerbals(),
                RecordingStore.CommittedRecordings, null, module.RawRecordingCrewByRecordingId, null,
                slot => module.GetActiveChainIndex(slot), ut => ut.ToString("F0"), null,
                module.FindDismissal).Roster;
        }

        private static KerbalsPresentation.RosterRow RowOf(KerbalsPresentation.RosterRowSet set, string name)
            => set.Involved.Single(r => r.Name == name);

        // catches: a kerbal booked to leave reading Available under the closed fold, or Retired.
        [Fact]
        public void KerbalsWindow_SaysWhenAKerbalIsDismissed_AboveTheFold()
        {
            RetiredStandInTests.LoadSlot(module, Jeb, Debwig);
            Flight("A", 1000, 2000);
            Flight("B", 1100, 1200, flownBy: Debwig);
            GameAction bob = RetiredStandInTests.Row(GameActionType.KerbalDismissal, 2650, "Bob Kerman");
            GameAction debwig = RetiredStandInTests.Row(GameActionType.KerbalDismissal, 2680, Debwig);

            At(2500, Fired, bob, debwig);
            var set = Window(Jeb, "Bob Kerman", Debwig, "Bill Kerman");
            Assert.Equal("Dismissed on 2700", RowOf(set, Jeb).StatusText);
            Assert.Equal("Dismissed on 2700, blocked by timeline until then.", RowOf(set, Jeb).StatusTooltipText);
            // One who never flew, and a retired stand-in.
            Assert.Equal("Dismissed on 2650", RowOf(set, "Bob Kerman").StatusText);
            Assert.Equal("Dismissed on 2680", RowOf(set, Debwig).StatusText);
            Assert.Equal(new[] { "Bill Kerman" }, set.Plain.Select(r => r.Name));
            Assert.Contains(logLines, l => l.Contains("KerbalsWindow: built VM") && l.Contains(" dismissed=3 "));
        }

        [Fact]
        public void KerbalsWindow_BeforeHisFlight_HeReadsAsDismissed_AndHisStandInAsStandIn()
        {
            RetiredStandInTests.LoadSlot(module, Jeb, Debwig);
            Flight("A", 1000, 2000);
            Flight("B", 1100, 1200, flownBy: Debwig);
            GameAction debwig = RetiredStandInTests.Row(GameActionType.KerbalDismissal, 2680, Debwig);

            At(1500, Fired, debwig);
            var set = Window(Jeb, Debwig);
            Assert.Equal("Dismissed on 2700", RowOf(set, Jeb).StatusText);
            Assert.Equal("Stand-in for " + Jeb, RowOf(set, Debwig).StatusText);
        }

        [Fact]
        public void KerbalsWindow_HeldPastTheDate_TheFlightAnswers()
        {
            Flight("A", 1000, 3500);
            At(2500, Fired);
            Assert.Equal("Reserved until 3500", RowOf(Window(Jeb), Jeb).StatusText);
            At(2800, Fired);
            Assert.Equal("Reserved until 3500", RowOf(Window(Jeb), Jeb).StatusText);
        }

        // catches: the slot of a kerbal who left putting him back in the list as Available.
        [Fact]
        public void KerbalsWindow_OneWhoLeft_IsNotListed_ExceptAboveHisStandIns()
        {
            RetiredStandInTests.LoadSlot(module, Jeb, Debwig);
            Flight("A", 1000, 2000);
            At(2700, Fired);
            var set = Window("Bill Kerman");
            Assert.DoesNotContain(set.Involved.Concat(set.Plain), r => r.Name == Jeb);

            Flight("B", 1100, 1200, flownBy: Debwig);
            At(2700, Fired);
            set = Window("Bill Kerman", Debwig);
            KerbalsPresentation.RosterRow row = RowOf(set, Jeb);
            Assert.Equal("Dismissed on 2700", row.StatusText);
            Assert.Null(row.StatusTooltipText);
            Assert.Equal("Retired", RowOf(set, Debwig).StatusText);
        }

        // ---------------- what else asked the old question ----------------

        [Fact]
        public void HomeAgain_TheTimelineStillKnowsHisName()
        {
            // A mod may not give him another name, and no contract repair may move him.
            Flight("A", 1000, 2000);
            At(2500);
            Assert.True(CrewModCompat.IsOnTimeline(Jeb));
            Assert.True((bool)typeof(KspStatePatcher).GetMethod("IsKerbalHeldFromAcceptEffect",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { module, Jeb }));
        }
    }
}
