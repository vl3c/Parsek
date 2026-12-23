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
    /// Owner ruling 2026-12-22 (todo STAND-IN-WHO-FLEW-IS-DELETED; design 9.4): once the original
    /// kerbal is back, a stand-in who flew a committed mission stays in the Astronaut Complex as
    /// retired, costs no crew place and can be dismissed, and a dismissed or already deleted one
    /// never comes back. The career here is the recorder's shape: the seat keeps the owner's name
    /// and the seat record beside it names the stand-in who flew.
    /// </summary>
    [Collection("Sequential")]
    public class RetiredStandInTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Debwig = "Debwig Kerman";
        private const string Zed = "Zed Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly KerbalsModule module = new KerbalsModule();
        private readonly HighLogic priorHighLogic = HighLogic.fetch;

        public RetiredStandInTests()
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

        private void Slot(string owner, params string[] chain) => LoadSlot(module, owner, chain);

        internal static void LoadSlot(KerbalsModule into, string owner, params string[] chain)
        {
            var parent = new ConfigNode("TEST");
            ConfigNode slot = parent.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slot.AddValue("owner", owner);
            slot.AddValue("trait", "Pilot");
            foreach (string name in chain)
                slot.AddNode("CHAIN_ENTRY").AddValue("name", name);
            into.LoadSlots(parent);
        }

        /// <summary>A committed flight of <paramref name="seatName"/>'s seat, flown by
        /// <paramref name="flownBy"/> when that is somebody else.</summary>
        internal static Recording Flight(string id, double startUT, double endUT, string seatName,
            string flownBy = null, KerbalEndState end = KerbalEndState.Recovered, bool recordInEndSnapshotOnly = false)
        {
            ConfigNode Snapshot(bool withRecord)
            {
                var vessel = new ConfigNode("VESSEL");
                vessel.AddNode("PART").AddValue("crew", seatName);
                if (withRecord && flownBy != null)
                    vessel.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", seatName + "|" + flownBy);
                return vessel;
            }
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                GhostVisualSnapshot = Snapshot(!recordInEndSnapshotOnly),
                VesselSnapshot = Snapshot(true),
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { seatName, end } }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        internal static GameAction Row(GameActionType type, double ut, string name)
        {
            return new GameAction
            {
                UT = ut, Type = type, KerbalName = name, KerbalRole = "Pilot", ActionId = type + "-" + name + "-" + ut
            };
        }

        /// <summary>One recalculation at <paramref name="nowUT"/> over every committed flight and
        /// the given roster rows.</summary>
        private void Walk(double nowUT, params GameAction[] rosterRows)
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
        }

        /// <summary>The player's dismissal of the stand-in, on the timeline.</summary>
        private static readonly GameAction Fired = Row(GameActionType.KerbalDismissal, 500, Debwig);

        /// <summary>Jeb flew A to UT 480; back before it, Debwig stood in for him and flew B to 425.</summary>
        private void JebHeldTo480_DebwigFlewTo425()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
        }

        // ---------------- kept, greyed out ----------------

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStandInWhoFlew_IsRetiredNotDeleted_WhenTheOwnerIsBack(bool recordInEndSnapshotOnly)
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig, recordInEndSnapshotOnly: recordInEndSnapshotOnly);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.True(roster.IsCrew(Debwig));
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.Equal(KerbalReservationKind.ReservedRetired, module.GetReservationKind(Debwig));
            Assert.True(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
            Assert.False(module.ShouldFilterFromCrewDialog(Jeb));
            Assert.Contains(logLines, l => l.Contains("Stand-in 'Debwig Kerman' displaced -> retired (used in recording)"));
        }

        [Fact]
        public void AStandInWhoNeverFlew_IsStillDeleted()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.False(roster.IsCrew(Debwig));
            Assert.Empty(module.RetiredKerbals);
        }

        [Fact]
        public void WhileTheOwnerIsHeld_TheStandInWhoFlewStaysTheActiveOne()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(430);
            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.Empty(module.RetiredKerbals);
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.True(module.ShouldBlockDismissal(Debwig));
        }

        [Fact]
        public void TheKerbalsWindowsRawCrew_StillShowsTheSeatsAsRecorded()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);
            Assert.DoesNotContain(Debwig, module.RawRecordingCrewByRecordingId["B"]);
        }

        [Fact]
        public void TwoStandInsOfOneOwner_WhoBothFlew_AreBothRetired()
        {
            Slot(Jeb, Debwig, Zed);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
            Flight("C", 412, 426, Jeb, flownBy: Zed);
            var roster = new FakeRoster(Jeb, Debwig, Zed);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Equal(new[] { Debwig, Zed }, module.RetiredKerbals.OrderBy(n => n, StringComparer.Ordinal));
            Assert.True(roster.IsCrew(Debwig) && roster.IsCrew(Zed));
            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.False(module.ShouldBlockDismissal(Zed));
        }

        [Fact]
        public void ADeadStandIn_IsLost_NotRetired()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig, end: KerbalEndState.Dead);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Empty(module.RetiredKerbals);
            Assert.Equal(KerbalReservationKind.ReservedActive, module.GetReservationKind(Debwig));
            Assert.True(module.ShouldBlockDismissal(Debwig));
            Assert.True(roster.IsCrew(Debwig));
        }

        [Fact]
        public void OwnerDeadForGood_TheStandInWhoFlewIsRetired_AndCanBeDismissed()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb, end: KerbalEndState.Dead);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
            var roster = new FakeRoster(Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.True(roster.IsCrew(Debwig));
            Assert.False(module.ShouldBlockDismissal(Debwig));
        }

        // ---------------- the player dismisses him ----------------

        [Fact]
        public void ARetiredStandIn_CanBeDismissed_AndTheAstronautComplexSaysRetired()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);

            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.Null(KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));
            StockUiDecoration row = AstronautRow(Debwig, StockUiDecorationQuery.AstronautAvailableTab, 480);
            Assert.Equal(StockUiDecorationKind.KerbalRetiredStandIn, row.Kind);
            Assert.True(row.Marked);
            Assert.False(row.Blocked);
        }

        [Fact]
        public void ADismissedStandIn_StaysGone_ThroughEveryLaterRecalculation()
        {
            JebHeldTo480_DebwigFlewTo425();
            var roster = new FakeRoster(Jeb);

            for (int i = 0; i < 3; i++)
            {
                Walk(500 + i, Fired);
                module.ApplyToRoster(roster);
            }

            Assert.False(roster.IsCrew(Debwig));
            Assert.Empty(roster.RecreateRequests);
            Assert.Empty(module.RetiredKerbals);
            Assert.False(module.IsManaged(Debwig));
            // Stock may give his name to a new applicant, and drops an old one through
            // KerbalRoster.Remove: no Parsek mark or dialog.
            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.Equal(StockUiDecorationKind.None,
                AstronautRow(Debwig, StockUiDecorationQuery.AstronautApplicantsTab, 502).Kind);
        }

        [Fact]
        public void OwnerHeldAgainAfterTheDismissal_ANewStandInTakesTheSeat()
        {
            JebHeldTo480_DebwigFlewTo425();
            Flight("D", 600, 700, Jeb);
            var roster = new FakeRoster(Jeb) { NextGenerated = Zed };

            Walk(600, Fired);
            module.ApplyToRoster(roster);

            Assert.Empty(roster.RecreateRequests);
            Assert.Equal(Zed, module.GetActiveOccupant(Jeb));
            Assert.Equal(new[] { Debwig, Zed }, module.Slots[Jeb].Chain);
            Assert.Null(module.FindActiveStandInOwner(Debwig));
            // Jeb and Zed share one place.
            var pairs = new List<StandInSeatCount.SeatPair>();
            StandInSeatCount.CollectSeatSharingPairs(
                module.SlotsWithoutLeavers().Values, module.IsReservedNow, _ => true, pairs);
            Assert.Equal(Zed, pairs.Single().StandIn);
        }

        [Fact]
        public void RewoundToBeforeTheDismissal_HeStandsInAgain_AndLeavesOnItsDate()
        {
            JebHeldTo480_DebwigFlewTo425();
            Ledger.AddAction(Fired);
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 409;
            var roster = new FakeRoster(Jeb, Debwig) { NextGenerated = Zed };

            // His own flight is ahead: he is booked for it (design 9.3) and Zed fills in.
            Walk(409, Fired);
            module.ApplyToRoster(roster);
            Assert.True(module.IsReservedNow(Debwig));
            Assert.Equal(Zed, module.GetActiveOccupant(Jeb));
            Assert.Equal(StockUiDecorationKind.KerbalDismissal,
                AstronautRow(Debwig, StockUiDecorationQuery.AstronautAvailableTab, 409).Kind);

            // It is over: he fills in again.
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 430;
            Walk(430, Fired);
            module.ApplyToRoster(roster);

            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.Equal(StockUiDecorationKind.KerbalStandIn,
                AstronautRow(Debwig, StockUiDecorationQuery.AstronautAvailableTab, 430).Kind);
            Assert.StartsWith("Standing in for", KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));

            // The owner is back, the date is still ahead: retired, and refused a second firing.
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 490;
            Walk(490, Fired);
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.StartsWith("Dismissed on", KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));

            CommittedFutureIndexCache.NowUtProviderForTesting = () => 500;
            Walk(500, Fired);
            Assert.False(module.IsManaged(Debwig));
        }

        [Fact]
        public void ADismissal_WaitsForTheFlightHeIsStillOn()
        {
            // Back before the dismissal, the player flew him again across its date.
            JebHeldTo480_DebwigFlewTo425();
            Flight("C", 490, 520, Jeb, flownBy: Debwig);

            Walk(510, Fired);
            Assert.True(module.IsReservedNow(Debwig));
            Assert.True(module.IsManaged(Debwig));

            Walk(520, Fired);
            Assert.False(module.IsManaged(Debwig));
            Assert.Empty(module.RetiredKerbals);
        }

        [Theory]
        [InlineData(null, false, false, false)]
        [InlineData(GameActionType.KerbalStandIn, false, false, false)]
        [InlineData(GameActionType.KerbalDismissal, false, false, true)]
        [InlineData(GameActionType.KerbalDismissal, true, false, false)]
        [InlineData(GameActionType.KerbalDismissal, false, true, false)]
        // Stock gave a gone stand-in's name to a new kerbal.
        [InlineData(GameActionType.KerbalHire, true, true, true)]
        [InlineData(GameActionType.KerbalRescue, false, false, true)]
        public void LeavesChain_Rule(GameActionType? row, bool reservedNow, bool flightAhead, bool expected)
        {
            Assert.Equal(expected, KerbalsModule.LeavesChain(row, reservedNow, flightAhead));
        }

        [Theory]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available, 0, true)]
        [InlineData(ProtoCrewMember.KerbalType.Applicant, ProtoCrewMember.RosterStatus.Available, 0, true)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Assigned, 0, false)]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Available, 0, false)]
        // An applicant stock drew, waiting or hired since: another kerbal of the name.
        [InlineData(ProtoCrewMember.KerbalType.Applicant, ProtoCrewMember.RosterStatus.Available, 90000, false)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available, 90000, false)]
        public void IsTheDismissedStandIn_Rule(ProtoCrewMember.KerbalType type,
            ProtoCrewMember.RosterStatus status, double giveUpUT, bool expected)
        {
            Assert.Equal(expected, KerbalsModule.IsTheDismissedStandIn(type, status, giveUpUT));
        }

        [Fact]
        public void TheEffectiveLedgerRebuild_SeesTheDismissal()
        {
            // The module every reader sees after a cutoff walk is rebuilt from the effective
            // ledger, which must carry the dismissal rows too.
            JebHeldTo480_DebwigFlewTo425();
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                foreach (GameAction a in LedgerOrchestrator.CreateKerbalAssignmentActions(
                             rec.RecordingId, rec.StartUT, rec.EndUT))
                    Ledger.AddAction(a);
            Ledger.AddAction(Row(GameActionType.KerbalDismissal, 500, Debwig));

            CrewReservationManager.RecomputeAfterCutoffWalk(499);
            Assert.Contains(Debwig, module.RetiredKerbals);
            CrewReservationManager.RecomputeAfterCutoffWalk(500);
            Assert.Empty(module.RetiredKerbals);
            Assert.True(module.HasLeftChain(Debwig));
        }

        [Fact]
        public void RewindLeadTime_ADismissalTheRewindSaveAlreadyHolds_StaysReached()
        {
            // The rewind winds the clock back behind the save it loaded; his dismissal is in it.
            JebHeldTo480_DebwigFlewTo425();
            LedgerHeldWindow.SetForTesting(505);
            try
            {
                Walk(495, Row(GameActionType.KerbalDismissal, 500, Debwig));
                Assert.True(module.HasLeftChain(Debwig));
            }
            finally
            {
                LedgerHeldWindow.ResetForTesting();
            }
        }

        // ---------------- already gone stays gone ----------------

        [Fact]
        public void AStandInAnOlderBuildDeleted_IsNotMadeAgain()
        {
            // The older build's save: the slot still names him, the roster no longer has him.
            JebHeldTo480_DebwigFlewTo425();
            var roster = new FakeRoster(Jeb);

            Walk(600);
            module.ApplyToRoster(roster);
            Walk(601);
            module.ApplyToRoster(roster);

            Assert.Empty(roster.RecreateRequests);
            Assert.False(roster.IsCrew(Debwig));
            Assert.DoesNotContain(logLines, l => l.Contains("Stand-in 'Debwig Kerman' displaced -> retired"));
        }

        [Fact]
        public void AStandInTheSeatNeedsNow_IsMadeAgain()
        {
            // The same save rewound to while the owner is held: the seat needs him.
            JebHeldTo480_DebwigFlewTo425();
            var roster = new FakeRoster(Jeb);

            Walk(430);
            module.ApplyToRoster(roster);

            Assert.Equal(new[] { Debwig }, roster.RecreateRequests);
        }

        // ---------------- the player's own kerbals ----------------

        [Fact]
        public void AHiredKerbalNamedInAChain_WhoNeverFlew_IsNotDeleted()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(560, Row(GameActionType.KerbalHire, 550, Debwig));
            module.ApplyToRoster(roster);

            Assert.True(roster.IsCrew(Debwig));
        }

        // ---------------- a ship that is still to appear ----------------

        /// <summary>Debwig, standing in, flew C across the dismissal's date and stayed aboard. The
        /// player watched it come (a replay), and the clock has passed its end.</summary>
        private Recording ShipDueWithHimAboard()
        {
            JebHeldTo480_DebwigFlewTo425();
            Recording rec = Flight("C", 490, 520, Jeb, flownBy: Debwig, end: KerbalEndState.Aboard);
            rec.TerminalStateValue = TerminalState.Landed;
            PlaybackScopeTracker.NotePlayhead("C", 480, 490);
            return rec;
        }

        [Fact]
        public void ADismissal_WaitsForTheShipThatStillHasToAppear()
        {
            // One warp step crossed the flight's end and the date; the recalculation runs first.
            Recording rec = ShipDueWithHimAboard();

            Walk(530, Fired);
            Assert.False(module.HasLeftChain(Debwig));
            Assert.True(module.MustDismissalWait(Debwig, _ => false));
            // Still booked for that flight, like the kerbal he covers (design 9.3).
            Assert.True(module.IsReservedNow(Debwig));

            // The ship is there: he waits for it to come home, as before.
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = 7002;
            Walk(531, Fired);
            Assert.True(module.MustDismissalWait(Debwig, _ => true));
            Assert.False(module.MustDismissalWait(Debwig, _ => false));
            Assert.False(module.IsReservedNow(Debwig));
        }

        [Theory]
        [InlineData("abandoned")]
        [InlineData("out of attempts")]
        [InlineData("unsafe orbit")]
        [InlineData("carried on by a later flight")]
        [InlineData("never replayed")]
        [InlineData("recovered by row")]
        public void AShipThatWillNotAppear_HoldsNoDismissal(string why)
        {
            Recording rec = ShipDueWithHimAboard();
            switch (why)
            {
                case "abandoned": rec.VesselSpawned = true; rec.SpawnAbandoned = true; break;
                case "out of attempts": rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts; break;
                case "unsafe orbit": rec.TerminalSpawnCannotSpawnSafely = true; break;
                case "carried on by a later flight": rec.TerminalSpawnSupersededByRecordingId = "D"; break;
                case "never replayed": PlaybackScopeTracker.ResetForTesting(); break;
                case "recovered by row":
                    Ledger.AddAction(new GameAction
                    {
                        UT = 525, Type = GameActionType.VesselRecovered, RecordingId = "C", ActionId = "rec-C"
                    });
                    break;
            }

            Walk(530, Fired);
            Assert.True(module.HasLeftChain(Debwig));
            Assert.False(module.MustDismissalWait(Debwig, _ => false));
        }

        [Fact]
        public void AStandInLeftAboard_CannotBeDismissed_UntilHisShipIsRecovered()
        {
            // The owner is lost, so the seat is closed; the stand-in is still aboard the ship his
            // flight left, held for it like any kerbal (design 9.3), and retired once it is home.
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb, end: KerbalEndState.Dead);
            Recording rec = Flight("C", 490, 520, Jeb, flownBy: Debwig, end: KerbalEndState.Aboard);
            rec.TerminalStateValue = TerminalState.Landed;
            PlaybackScopeTracker.NotePlayhead("C", 480, 490);

            Walk(530);
            Assert.True(module.IsReservedNow(Debwig));
            Assert.True(module.ShouldBlockDismissal(Debwig));

            rec.VesselSpawned = true;
            Walk(540, new GameAction
            {
                UT = 535, Type = GameActionType.KerbalRecovered, KerbalName = Jeb, RecordingId = "C"
            });
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.False(module.ShouldBlockDismissal(Debwig));
        }

        // ---------------- the live connections ----------------

        private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        /// <summary>A loaded game whose stock roster holds these kerbals: crew, at the complex.</summary>
        internal static KerbalRoster StockRoster(params string[] names)
        {
            const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
            var roster = Blank<KerbalRoster>();
            var kerbals = new DictionaryValueList<string, ProtoCrewMember>();
            typeof(KerbalRoster).GetField("kerbals", field).SetValue(roster, kerbals);
            foreach (string name in names)
            {
                var pcm = Blank<ProtoCrewMember>();
                typeof(ProtoCrewMember).GetField("_name", field).SetValue(pcm, name);
                kerbals.Add(name, pcm);
            }
            var game = Blank<Game>();
            game.CrewRoster = roster;
            game.flightState = Blank<FlightState>();
            game.flightState.protoVessels = new List<ProtoVessel>();
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            HighLogic.CurrentGame = game;
            return roster;
        }

        [Fact]
        public void TheOwnersShipSpawning_KeepsTheStandInWhoFlew_AndRemovesOneWhoDidNot()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, Zed);
            JebHeldTo480_DebwigFlewTo425();
            Walk(430);
            var ship = new ConfigNode("VESSEL");
            ship.AddNode("PART").AddValue("crew", Jeb);

            CrewReservationManager.SetReplacement(Jeb, Debwig);
            CrewReservationManager.UnreserveCrewInSnapshot(ship);
            Assert.NotNull(roster[Debwig]);

            CrewReservationManager.SetReplacement(Jeb, Zed);
            CrewReservationManager.UnreserveCrewInSnapshot(ship);
            Assert.Null(roster[Zed]);
        }

        /// <summary>The dismissal pass a recalculation makes, over the live roster.</summary>
        private void DismissalPass(params GameAction[] rows)
        {
            typeof(LedgerOrchestrator).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "ApplyReachedCommittedDismissals")
                .Invoke(null, new object[] { new List<GameAction>(rows), module });
        }

        /// <summary>What stock's SackAvailable leaves the Harmony postfix: an applicant.</summary>
        private static void Sack(KerbalRoster roster, string name)
        {
            typeof(ProtoCrewMember).GetField("_type", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(roster[name], ProtoCrewMember.KerbalType.Applicant);
            typeof(KerbalSackPatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { roster, roster[name] });
        }

        private static ProtoVessel ShipCarrying(ProtoCrewMember kerbal)
        {
            var part = Blank<ProtoPartSnapshot>();
            part.protoModuleCrew = new List<ProtoCrewMember> { kerbal };
            var ship = Blank<ProtoVessel>();
            ship.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
            return ship;
        }

        [Fact]
        public void ThePlayersDismissal_TakesARetiredStandInOffTheRoster_BeforeTheListIsRefilled()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, "Bob Kerman");
            JebHeldTo480_DebwigFlewTo425();
            Walk(500);

            Sack(roster, "Bob Kerman");
            Assert.Equal(new[] { "Bob Kerman" }, roster.Applicants.Select(k => k.name));
            Sack(roster, Debwig);
            Assert.Null(roster[Debwig]);
            Assert.Equal(new[] { "Bob Kerman" }, roster.Applicants.Select(k => k.name));
            Assert.Contains(logLines, l => l.Contains(
                "Dismissed stand-in 'Debwig Kerman' removed from the roster for good (was Applicant)"));
        }

        [Fact]
        public void ARetiredStandInAboardAShip_CannotBeDismissed()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig);
            JebHeldTo480_DebwigFlewTo425();
            Walk(500);
            Assert.False(module.ShouldBlockDismissal(Debwig));
            HighLogic.CurrentGame.flightState.protoVessels.Add(ShipCarrying(roster[Debwig]));
            Assert.True(module.ShouldBlockDismissal(Debwig));
        }

        [Fact]
        public void TheLiveDismissalPass_RemovesHim_OnceHisShipHasComeAndHeIsAboardNone()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, "Bob Kerman");
            Recording rec = ShipDueWithHimAboard();
            GameAction bobFired = Row(GameActionType.KerbalDismissal, 500, "Bob Kerman");

            Walk(530, Fired);
            DismissalPass(Fired, bobFired);
            Assert.NotNull(roster[Debwig]);
            Assert.Contains(logLines, l => l.Contains(
                "Committed dismissal reached but 'Debwig Kerman' still stands in or is aboard a ship"));
            // Bob never stood in: stock's own applicant, as before.
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, roster["Bob Kerman"].type);

            // The spawn was given up, but a ship on hand carries him.
            rec.VesselSpawned = true;
            rec.SpawnAbandoned = true;
            HighLogic.CurrentGame.flightState.protoVessels.Add(ShipCarrying(roster[Debwig]));
            Walk(531, Fired);
            DismissalPass(Fired, bobFired);
            Assert.NotNull(roster[Debwig]);

            HighLogic.CurrentGame.flightState.protoVessels.Clear();
            DismissalPass(Fired, bobFired);
            Assert.Null(roster[Debwig]);
            Assert.NotNull(roster["Bob Kerman"]);
            Assert.Contains(logLines, l => l.Contains(
                "Dismissed stand-in 'Debwig Kerman' removed from the roster for good (was Crew)"));
        }

        [Theory]
        // A save made inside stock's dismissal call holds him as an applicant.
        [InlineData(0, false, true)]
        // Stock drew a new applicant of his name, still waiting or hired by the player.
        [InlineData(90000, false, false)]
        [InlineData(90000, true, false)]
        public void ALoadThatFindsHisName_RemovesTheStandIn_NeverAnotherKerbal(
            double giveUpUT, bool hired, bool removed)
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig);
            roster[Debwig].UTaR = giveUpUT;
            if (!hired)
                typeof(ProtoCrewMember).GetField("_type", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(roster[Debwig], ProtoCrewMember.KerbalType.Applicant);
            JebHeldTo480_DebwigFlewTo425();
            GameAction[] rows = hired
                ? new[] { Fired, Row(GameActionType.KerbalHire, 550, Debwig) }
                : new[] { Fired };

            Walk(560, rows);
            module.ApplyToRoster(roster);
            DismissalPass(rows);

            Assert.Equal(removed, roster[Debwig] == null);
            Assert.False(module.IsManaged(Debwig));
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));
            if (hired) Assert.Equal(ProtoCrewMember.KerbalType.Crew, roster[Debwig].type);
        }

        [Fact]
        public void TheLiveCrewCount_LeavesTheRetiredStandInOut()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, Zed);
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);
            Assert.Equal(2, StandInSeatCount.AdjustLiveCount(roster, 3));
            Assert.Contains(logLines, l => l.Contains("Active crew count: raw=3 seatSharingPairs=0 result=2 retired=1"));
        }

        // ---------------- the Kerbals window ----------------

        [Fact]
        public void KerbalsWindow_ListsARetiredStandIn_OnlyWhileTheRosterHasHim()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);

            Assert.Contains(WindowRows(Jeb, Debwig), r => r.Name == Debwig && r.StatusText == "Retired");
            Assert.DoesNotContain(WindowRows(Jeb), r => r.Name == Debwig);
        }

        private List<KerbalsPresentation.RosterRow> WindowRows(params string[] roster)
        {
            var set = KerbalsPresentation.BuildRosterRows(
                roster.Select(n => new KerbalsPresentation.RosterKerbal { Name = n, Trait = "Pilot" }).ToList(),
                module.SlotsWithoutLeavers(), module.ActiveReservations, module.GetRetiredKerbals(), null,
                slot => module.GetActiveChainIndex(slot), ut => "D");
            return set.Involved.Concat(set.Plain).ToList();
        }

        private StockUiDecoration AstronautRow(string name, string tab, double nowUT)
        {
            return StockUiDecorationQuery.ForAstronautComplex(CommittedFutureIndexCache.Current, nowUT,
                new[] { new StockUiItem(name, tab) },
                StockUiOverlayController.BuildLiveAstronautContext(null), ut => "D").Single();
        }

        /// <summary>The stock roster's crew, by name.</summary>
        internal sealed class FakeRoster : KerbalsModule.IKerbalRosterFacade
        {
            private readonly HashSet<string> crew;
            internal readonly List<string> RecreateRequests = new List<string>();
            internal string NextGenerated;

            internal FakeRoster(params string[] crew)
            {
                this.crew = new HashSet<string>(crew, StringComparer.Ordinal);
            }

            internal bool IsCrew(string name) => crew.Contains(name);

            public bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status)
            {
                status = ProtoCrewMember.RosterStatus.Available;
                return crew.Contains(name);
            }

            public bool TryCreateGeneratedStandIn(string trait, out string generatedName)
            {
                generatedName = NextGenerated;
                NextGenerated = null;
                return generatedName != null && crew.Add(generatedName);
            }

            public bool TryRecreateStandIn(string desiredName, string trait)
            {
                RecreateRequests.Add(desiredName);
                return crew.Add(desiredName);
            }

            public bool TryRemove(string name) => crew.Remove(name);
            public bool IsKerbalOnLiveVessel(string kerbalName) => false;
            public bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId) => false;
            public List<KerbalCareerLogEntry> GetCareerLogEntries(string kerbalName) => null;
            public int AppendCareerLogEntries(string kerbalName, IReadOnlyList<KerbalCareerLogEntry> entries) => -1;

            public KerbalsModule.FlightCounterAdvance AdvanceFlightCounters(string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore)
            {
                careerFlightBefore = 0;
                flightLogFlightBefore = 0;
                return KerbalsModule.FlightCounterAdvance.Unchanged;
            }
        }
    }
}
