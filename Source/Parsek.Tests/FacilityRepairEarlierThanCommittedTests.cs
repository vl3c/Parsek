using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-06 for facility repairs: after a rewind the player may repair a
    /// destroyed building earlier than the timeline does, paid from free money now, when the
    /// covering committed repair is paid; the walk then finds the building intact at the
    /// committed repair and charges nothing for it (<c>FundsModule.ShouldChargeFacilityRepair</c>,
    /// <see cref="GameActionNotCountedReason.FacilityAlreadyIntact"/>). That rule reads walk
    /// order alone, so a repair row with no capture number does not hold the Repair; only a
    /// covering repair of cost 0 does. Upgrade and Rebuild stay blocked by a covering repair of
    /// any cost (stock's free ResetStructures would rewrite it).
    /// </summary>
    [Collection("Sequential")]
    public class FacilityRepairEarlierThanCommittedTests : IDisposable
    {
        private const double Year = 1000.0;
        private const string Vab = "SpaceCenter/VehicleAssemblyBuilding";
        private const string VabBuilding = "SpaceCenter/VehicleAssemblyBuilding/Facility/Building";
        private const string VabTower = "SpaceCenter/VehicleAssemblyBuilding/Facility/Tower";

        private static readonly Func<double, string> Fmt =
            ut => "D" + ((long)(ut / 100.0)).ToString(CultureInfo.InvariantCulture);

        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> dialogs = new List<string>();

        public FacilityRepairEarlierThanCommittedTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            FacilityDisplayNames.FacilityNameLookupForTesting = id => null;
            CommittedActionDialog.TestHookForTesting = (title, reason, detail) => dialogs.Add(reason);
        }

        public void Dispose()
        {
            CommittedActionDialog.TestHookForTesting = null;
            FacilityDisplayNames.FacilityNameLookupForTesting = null;
            CommittedFutureIndexCache.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Helpers
        // ================================================================

        private FundsModule WalkFunds(List<GameAction> actions, double? cutoff = null)
        {
            modules.Clear();
            var funds = new FundsModule();
            modules.Register(new MilestonesModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(new ContractsModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(new ScienceModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(new ReputationModule(), RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(new FacilitiesModule(), RecalculationModuleSet.ModuleTier.Facilities);
            RecalculationEngine.Recalculate(modules, actions, cutoff);
            return funds;
        }

        private static List<GameAction> Seeds(float funds) => new List<GameAction>
        {
            new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = funds },
            new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 0f },
            new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 0f },
        };

        private static GameAction Destroy(double ut, long cseq, string building = VabBuilding) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.FacilityDestruction, FacilityId = building
        };

        private static GameAction Repair(double ut, long cseq, float cost, string building = VabBuilding) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.FacilityRepair, FacilityId = building, FacilityCost = cost
        };

        private static List<FacilityRepairCapture.BuildingRepairInput> Down() =>
            new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = true, RepairCost = 4000f }
            };

        private static CommittedFutureIndex IndexOf(List<GameAction> ledger) =>
            CommittedFutureIndex.Build(ledger, id => true, id => null, null);

        /// <summary>The old timeline: 100k, the VAB destroyed at 0.5Y, repaired for 4000 at 3Y.</summary>
        private static List<GameAction> OldTimeline(out GameAction committedRepair, long repairCseq = 9, float cost = 4000f)
        {
            var ledger = Seeds(100000f);
            ledger.Add(Destroy(0.5 * Year, 5));
            committedRepair = Repair(3 * Year, repairCseq, cost);
            ledger.Add(committedRepair);
            return ledger;
        }

        // ================================================================
        // The ruling
        // ================================================================

        // catches: the old repair block on a paid covering repair, and a walk that charges both.
        [Fact]
        public void RepairedEarly_IsAllowed_WithTheNote_ChargedOnce_AndTheOldRepairIsNotCounted()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            double now = 1 * Year;
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsFacilityRepairBlocked(index, Down(), now));
            Assert.Empty(StockUiReservationPredicates.FacilityRepairHolders(index, Down(), now));
            Assert.Single(StockUiReservationPredicates.FacilityRepairsLeftToIntactRule(index, Down(), now));
            var d = StockUiDecorationQuery.ForFacilityMenuRepair(index, now, Vab, Down(), replaying: false, formatDate: Fmt);
            Assert.False(d.Marked || d.Blocked);
            Assert.Equal("Repaired on D30 on timeline. You can repair earlier: the later repair is then not charged.", d.Note);
            // The note is never shown during an action replay (the replay decoration is bare).
            Assert.Null(StockUiDecorationQuery.ForFacilityMenuRepair(index, now, Vab, Down(), replaying: true, formatDate: Fmt).Note);
            // Free money now: the 4000 reserved for the committed repair cannot pay for the early one.
            Assert.Equal(96000.0, WalkFunds(ledger, now).GetAvailableFunds(), 3);

            var early = Repair(1 * Year, 20, 4000f);
            ledger.Add(early);
            var funds = WalkFunds(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, committed.NotCountedReason);
            Assert.Equal(96000.0, funds.GetRunningBalance(), 3);
            Assert.Contains(logLines, l => l.Contains("FacilityRepair not charged: building '" + VabBuilding + "' is already intact"));
            Assert.Equal(96000.0, WalkFunds(ledger, 1 * Year).GetRunningBalance(), 3);
            Assert.Equal(96000.0, WalkFunds(ledger, 3 * Year - 1).GetRunningBalance(), 3);
            Assert.Equal(96000.0, WalkFunds(ledger, 3 * Year).GetRunningBalance(), 3);

            // Part C: the committed repair is now a not-counted row; it is not named.
            index = IndexOf(ledger);
            var row = index.FirstFuture(CommittedFutureKind.FacilityRepair, VabBuilding, 2 * Year);
            Assert.True(row.OwnedNotCounted);
        }

        // An unnumbered paid repair does not block: the intact rule reads walk order alone, so
        // it is not charged after an earlier repair either.
        [Theory]
        [InlineData(0L)]
        [InlineData(CaptureSequence.Unsequenced)]
        public void AnUnnumberedPaidRepair_DoesNotBlock_AndTheWalkStillDoesNotChargeIt(long cseq)
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, repairCseq: cseq);
            Assert.False(StockUiReservationPredicates.IsFacilityRepairBlocked(IndexOf(ledger), Down(), 1 * Year));

            ledger.Add(Repair(1 * Year, 20, 4000f));
            var funds = WalkFunds(ledger);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, committed.NotCountedReason);
            Assert.Equal(96000.0, funds.GetRunningBalance(), 3);
        }

        // A free covering repair still holds: repairing now would pay for what the timeline
        // gets free.
        [Fact]
        public void AFreeCoveringRepair_HoldsTheRepair_WithTheBlockText()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, cost: 0f);
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsFacilityRepairBlocked(index, Down(), 1 * Year));
            Assert.Null(StockUiReservationPredicates.NoteFacilityRepair(index, Down(), 1 * Year, Fmt));
            var d = StockUiDecorationQuery.ForFacilityMenuRepair(index, 1 * Year, Vab, Down(), replaying: false, formatDate: Fmt);
            Assert.True(d.Marked && d.Blocked);
            Assert.Null(d.Note);
            Assert.Equal("Repaired on D30, blocked by timeline until then.", d.Why);
        }

        // Upgrade and Rebuild repair the building for free (ResetStructures), so a covering
        // repair of any cost still holds both.
        [Theory]
        [InlineData(4000f)]
        [InlineData(0f)]
        public void ACoveringRepairOfAnyCost_StillHoldsUpgradeAndRebuild(float cost)
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, cost: cost);
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Down(), 1 * Year));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, Down(), 1 * Year));
            var up = StockUiDecorationQuery.ForFacilityMenu(index, 1 * Year, Vab, Down(), false, Fmt);
            Assert.True(up.Marked && up.Blocked);
            Assert.Null(up.Note);
        }

        // catches: a second rewind to before the early repair naming the not-counted repair.
        [Fact]
        public void ASecondRewindToBeforeTheEarlyRepair_NamesTheEarlyRepairOnly()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            var early = Repair(1 * Year, 20, 4000f);
            ledger.Add(early);

            double now = 0.7 * Year;
            var index = IndexOf(ledger);
            // The committed repair at D30 is owned, not counted (the early one repairs first in
            // the walk), so only the early repair covers the destruction and is named.
            var covering = StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, Down(), now);
            Assert.Single(covering);
            Assert.Equal(1 * Year, covering[0].UT);
            Assert.False(StockUiReservationPredicates.IsFacilityRepairBlocked(index, Down(), now));
            var left = StockUiReservationPredicates.FacilityRepairsLeftToIntactRule(index, Down(), now);
            Assert.Single(left);
            Assert.Equal(1 * Year, left[0].UT);
            Assert.Equal("Repaired on D10 on timeline. You can repair earlier: the later repair is then not charged.",
                StockUiReservationPredicates.NoteFacilityRepair(index, Down(), now, Fmt));

            Assert.Equal(100000.0, WalkFunds(ledger, now).GetRunningBalance(), 3);
            Assert.Equal(96000.0, WalkFunds(ledger, 1 * Year).GetRunningBalance(), 3);
            WalkFunds(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, committed.NotCountedReason);
        }

        [Fact]
        public void ANeverRewoundCareer_IsUnchanged()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            Assert.Empty(CommittedFutureIndex.CollectIntactRepairs(ledger));
            var funds = WalkFunds(ledger);
            Assert.True(committed.Effective);
            Assert.Equal(96000.0, funds.GetRunningBalance(), 3);
            // Past the repair nothing covers the building, so no note and no block.
            Assert.False(StockUiReservationPredicates.IsFacilityRepairBlocked(IndexOf(ledger), Down(), 4 * Year));
            Assert.Null(StockUiReservationPredicates.NoteFacilityRepair(IndexOf(ledger), Down(), 4 * Year, Fmt));
        }

        // ================================================================
        // CollectIntactRepairs: the walk's own rule over walk order
        // ================================================================

        [Fact]
        public void CollectIntactRepairs_ReplaysTheWalksRule_PerBuilding_InWalkOrder()
        {
            var d1 = Destroy(100, 1);
            var r1 = Repair(200, 2, 4000f);
            var r2 = Repair(300, 3, 4000f);          // intact after r1
            var d2 = Destroy(400, 4);
            var r3 = Repair(500, 5, 4000f);          // destroyed again: charged
            var otherRepair = Repair(250, 6, 100f, VabTower); // no row for the tower: charged
            var list = new List<GameAction> { r3, d2, r2, r1, d1, otherRepair };

            var intact = CommittedFutureIndex.CollectIntactRepairs(list);
            Assert.Single(intact);
            Assert.Contains(r2, intact);
            Assert.Empty(CommittedFutureIndex.CollectIntactRepairs(null));
            Assert.Empty(CommittedFutureIndex.CollectIntactRepairs(new List<GameAction> { d1 }));

            // The walk agrees row by row.
            var ledger = Seeds(100000f);
            ledger.AddRange(list);
            WalkFunds(ledger);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, r2.NotCountedReason);
            Assert.True(r1.Effective && r3.Effective && otherRepair.Effective);
        }

        // ================================================================
        // The backstop and its log lines
        // ================================================================

        [Fact]
        public void Backstop_APaidRepair_IsAllowedWithTheInfoLine_AFreeOneIsRefusedWithTheBlockLine()
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(3 * Year, 0, 4000f));

            Assert.False(FacilityRepairBlock.TryBlockFacilityRepairForBuildings(Vab, Down()));
            Assert.Empty(dialogs);
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: '" + Vab + "'")
                && l.Contains("1 paid committed future repair(s) left to the intact rule")
                && l.Contains("first building='" + VabBuilding + "'"));

            Ledger.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(3 * Year, 0, 0f));
            Assert.True(FacilityRepairBlock.TryBlockFacilityRepairForBuildings(Vab, Down()));
            Assert.Single(dialogs);
            Assert.Contains(logLines, l => l.Contains("Blocking facility repair: '" + Vab + "'")
                && l.Contains("already repaired by a committed future row, first building="));
        }

        // ================================================================
        // The Timeline row hover
        // ================================================================

        [Fact]
        public void TimelineHover_ARepairRowNamesNoHold_AndItsNotCountedTextSaysWhy()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            var entry = new TimelineEntry { UT = committed.UT, Action = committed, Source = TimelineSource.GameAction };
            Assert.Null(ReservationExplanation.ForTimelineRow(entry, IndexOf(ledger), 1 * Year, Fmt));
            Assert.Equal("Not counted: already repaired earlier on timeline, so nothing was charged.",
                TimelineRowHover.NotCounted(GameActionNotCountedReason.FacilityAlreadyIntact));
        }
    }
}
