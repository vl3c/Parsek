using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner rulings 2026-12-06 for facility repairs: after a rewind the player may repair a
    /// destroyed building earlier than the timeline does, paid from free money now, whatever
    /// the covering committed repair costs; the walk then finds the building intact at the
    /// committed repair and charges nothing for it (<c>FundsModule.ShouldChargeFacilityRepair</c>,
    /// <see cref="GameActionNotCountedReason.FacilityAlreadyIntact"/>). That rule reads walk
    /// order alone, so a repair row with no capture number does not hold the Repair either,
    /// and a covering repair of cost 0 does not (23:32: paying earlier for what the timeline
    /// gets free is the player's choice). Upgrade and Rebuild stay blocked by a covering
    /// repair of any cost (stock's free ResetStructures would rewrite it).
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
            Assert.False(StockUiDecorationQuery.ForFacilityMenuRepair(IndexOf(ledger), 1 * Year, Vab, Down(), false, Fmt).Blocked);

            ledger.Add(Repair(1 * Year, 20, 4000f));
            var funds = WalkFunds(ledger);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, committed.NotCountedReason);
            Assert.Equal(96000.0, funds.GetRunningBalance(), 3);
        }

        // catches: a free covering repair still holding the Repair (owner ruling 2026-12-06
        // 23:32: paying earlier for what the timeline gets free is the player's choice), and
        // a walk that does not keep the early price for good.
        [Fact]
        public void AFreeCoveringRepair_IsAllowedEarlier_WithTheFreeNote_AndOnlyTheEarlyPriceIsCharged()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, cost: 0f);
            var index = IndexOf(ledger);

            var d = StockUiDecorationQuery.ForFacilityMenuRepair(index, 1 * Year, Vab, Down(), replaying: false, formatDate: Fmt);
            Assert.False(d.Marked || d.Blocked);
            Assert.Equal(StockUiDecorationKind.None, d.Kind);
            Assert.Equal("Repaired on D30 on timeline at no cost. You can repair earlier, but you pay for it now.", d.Note);
            Assert.Equal(100000.0, WalkFunds(ledger, 1 * Year).GetAvailableFunds(), 3);

            var early = Repair(1 * Year, 20, 4000f);
            ledger.Add(early);
            WalkFunds(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, committed.NotCountedReason);
            Assert.Equal(100000.0, WalkFunds(ledger, 1 * Year - 1).GetRunningBalance(), 3);
            foreach (double at in new[] { 1 * Year, 3 * Year - 1, 3 * Year, 10 * Year })
                Assert.Equal(96000.0, WalkFunds(ledger, at).GetRunningBalance(), 3);
            Assert.Equal(96000.0, WalkFunds(ledger).GetRunningBalance(), 3);
        }

        // The free repair stock's Upgrade makes (ResetStructures) on the committed timeline
        // holds neither Repair nor Upgrade (owner ruling 2026-12-08). Repairing first is still
        // allowed: it is paid now, the later free repair is then not counted, and the later
        // upgrade stays counted until the player buys it.
        [Fact]
        public void AFreeRepairThatCameWithALevelChange_RepairFirst_IsAllowed_AndTheUpgradeStaysCounted()
        {
            var ledger = Seeds(500000f);
            ledger.Add(Destroy(0.5 * Year, 5));
            var freeRepair = Repair(3 * Year, 9, 0f);
            var upgrade = UpgradeRow(3 * Year, 10);
            ledger.Add(freeRepair);
            ledger.Add(upgrade);
            double now = 1 * Year;
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Down(), now));
            Assert.False(StockUiDecorationQuery.ForFacilityMenuRepair(index, now, Vab, Down(), false, Fmt).Blocked);

            ledger.Add(Repair(now, 20, 4000f));
            index = IndexOf(ledger);
            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Intact(), now));
            WalkFunds(ledger);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, freeRepair.NotCountedReason);
            Assert.True(upgrade.Effective);
            Assert.Equal(500000.0 - 4000.0 - 150000.0, WalkFunds(ledger).GetRunningBalance(), 3);
        }

        // ================================================================
        // Owner ruling 2026-12-08: an upgrade earlier than the committed one, over a free
        // covering repair (todo FACILITY-UPGRADE-EARLY-BLOCKED-BY-ITS-OWN-FREE-REPAIR)
        // ================================================================

        private static GameAction UpgradeRow(double ut, long cseq, float cost = 150000f) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.FacilityUpgrade,
            FacilityId = Vab, ToLevel = 2, FacilityCost = cost
        };

        private static List<FacilityRepairCapture.BuildingRepairInput> Intact() =>
            new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = false, RepairCost = 4000f }
            };

        // catches: the Upgrade held by its own later free repair (the old rule held it for a
        // covering repair of any cost), a walk that charges the early upgrade and the old one,
        // or a later free repair the walk counts again after the early upgrade repaired the
        // building. Stock's UpgradeFacility runs ResetStructures (DestructibleBuilding.Reset:
        // intact, not destroyed) before SetLevel, so the early click writes a free repair row
        // and the upgrade row together, as the recorder does.
        [Theory]
        [InlineData(4.0, 4.0, "Upgraded to level 2 on D40 and repaired on D40")]
        [InlineData(3.0, 4.0, "Repaired on D30 and upgraded to level 2 on D40")]
        public void UpgradedEarly_OverAFreeCoveringRepair_IsAllowed_PaidOnce_TheLaterRowsAreNotCounted(
            double repairYear, double upgradeYear, string fact)
        {
            double repairUT = repairYear * Year, upgradeUT = upgradeYear * Year;
            var ledger = Seeds(500000f);
            ledger.Add(Destroy(0.5 * Year, 5));
            var laterRepair = Repair(repairUT, 9, 0f);
            var laterUpgrade = UpgradeRow(upgradeUT, 10);
            ledger.Add(laterRepair);
            ledger.Add(laterUpgrade);
            double now = 1 * Year;
            var index = IndexOf(ledger);

            // One predicate: the menu, the UpgradeFacility refusal and its text read the blockers.
            Assert.Empty(StockUiReservationPredicates.FacilityUpgradeBlockers(index, Vab, Down(), now));
            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Down(), now));
            Assert.Single(StockUiReservationPredicates.FreeRepairsLeftToFacilityUpgrade(index, Down(), now));
            // Rebuild stays held as before (every level change and every covering repair).
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, Down(), now));
            var d = StockUiDecorationQuery.ForFacilityMenu(index, now, Vab, Down(), replaying: false, formatDate: Fmt);
            Assert.False(d.Marked || d.Blocked);
            Assert.Equal(StockUiDecorationKind.None, d.Kind);
            Assert.Equal(fact + " on timeline. You can upgrade earlier: it repairs the building now, and the later "
                + "upgrade and repair are then not charged.", d.Note);
            Assert.StartsWith(fact, StockUiReservationPredicates.NoteFacilityUpgrade(index, Vab, Down(), now, Fmt));
            // Free money now: the 150k reserved for the later upgrade cannot pay for the early one.
            Assert.Equal(500000.0, WalkFunds(ledger, now).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, now).GetAvailableFunds(), 3);

            // The player upgrades now: stock's reset repairs the building (a free repair row),
            // then the level change, both captured after the committed rows.
            var earlyRepair = Repair(now, 20, 0f);
            var earlyUpgrade = UpgradeRow(now, 21);
            ledger.Add(earlyRepair);
            ledger.Add(earlyUpgrade);

            WalkFunds(ledger);
            Assert.True(earlyRepair.Effective);
            Assert.True(earlyUpgrade.Effective);
            Assert.False(laterRepair.Effective);
            Assert.Equal(GameActionNotCountedReason.FacilityAlreadyIntact, laterRepair.NotCountedReason);
            Assert.False(laterUpgrade.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, laterUpgrade.NotCountedReason);

            // Funds at each step: before the early upgrade, after it, past the old repair, past
            // the old upgrade, and at the end; the upgrade is charged once, nothing else moves.
            Assert.Equal(500000.0, WalkFunds(ledger, now - 1).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, now).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, repairUT - 1).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, repairUT).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, upgradeUT).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger, 10 * Year).GetRunningBalance(), 3);
            Assert.Equal(350000.0, WalkFunds(ledger).GetRunningBalance(), 3);
            // Nothing is reserved past the early upgrade: free money equals the balance.
            Assert.Equal(350000.0, WalkFunds(ledger, now).GetAvailableFunds(), 3);

            // Not counted, not named: both later rows leave the note; the owned upgrade still
            // holds the Rebuild until its date.
            index = IndexOf(ledger);
            Assert.True(index.FirstFuture(CommittedFutureKind.FacilityRepair, VabBuilding, now).OwnedNotCounted);
            Assert.Null(StockUiReservationPredicates.NoteFacilityUpgrade(index, Vab, Intact(), now, Fmt));
            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Intact(), now));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, Intact(), now));
        }

        // catches: the free-repair release spreading to a paid covering repair (the upgrade's
        // free reset would then leave the recorded paid repair uncharged). A paid covering
        // repair holds Upgrade and Rebuild beside a free one and an ordinary upgrade, and the
        // refusal names only the paid repair.
        [Fact]
        public void APaidCoveringRepair_StillHoldsTheUpgrade_BesideAFreeOne_AndOnlyItIsNamed()
        {
            var ledger = Seeds(500000f);
            ledger.Add(Destroy(0.5 * Year, 5));
            ledger.Add(Destroy(0.5 * Year, 6, VabTower));
            ledger.Add(Repair(3 * Year, 9, 4000f));
            ledger.Add(Repair(4 * Year, 10, 0f, VabTower));
            ledger.Add(UpgradeRow(4 * Year, 11));
            var both = new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = true, RepairCost = 4000f },
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabTower, IsDestroyed = true, RepairCost = 1000f }
            };
            var index = IndexOf(ledger);
            double now = 1 * Year;

            var blockers = StockUiReservationPredicates.FacilityUpgradeBlockers(index, Vab, both, now);
            Assert.Single(blockers);
            Assert.Equal(VabBuilding, blockers[0].Key);
            Assert.True(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, both, now));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, both, now));
            var d = StockUiDecorationQuery.ForFacilityMenu(index, now, Vab, both, replaying: false, formatDate: Fmt);
            Assert.True(d.Marked && d.Blocked);
            Assert.Null(d.Note);
            Assert.StartsWith("Repaired on D30", d.Why);
            Assert.DoesNotContain("D40", d.Why);
            Assert.Equal(d.Why, StockUiReservationPredicates.ExplainFacilityUpgrade(index, Vab, both, now, Fmt).Body);
        }

        // The backstop the click runs (UpgradeFacility prefix) reads the same predicate: a free
        // covering repair is allowed with an Info line naming it, a paid one refused with the
        // dialog.
        [Fact]
        public void Backstop_AFreeCoveringRepairIsAllowed_APaidOneIsRefused()
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(4 * Year, 0, 0f));
            Ledger.AddAction(UpgradeRow(4 * Year, 0));

            Assert.False(FacilityUpgradePatch.TryBlockFacilityUpgradeFor(Vab, Down()));
            Assert.Empty(dialogs);
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityUpgradePatch]")
                && l.Contains("Allowing facility upgrade: '" + Vab + "' - 1 committed future upgrade row(s) left to the "
                    + "purchase state rule and 1 free committed future repair(s) covering the destruction left to the "
                    + "intact rule")
                && l.Contains("first building='" + VabBuilding + "' ut=4000"));
            Assert.DoesNotContain(logLines, l => l.Contains("Blocking facility upgrade"));

            Ledger.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            logLines.Clear();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(3 * Year, 0, 4000f));
            Ledger.AddAction(UpgradeRow(4 * Year, 0));
            Assert.True(FacilityUpgradePatch.TryBlockFacilityUpgradeFor(Vab, Down()));
            Assert.Single(dialogs);
            Assert.Contains(logLines, l => l.Contains("Blocking facility upgrade: '" + Vab + "'")
                && l.Contains("1 paid committed future repair(s) cover a destruction"));
        }

        // Some covering repairs free, some paid: the note says the player pays now and no later
        // repair is charged, true of both.
        [Fact]
        public void MixedFreeAndPaidCoveringRepairs_TheNoteSaysNoLaterRepairIsCharged()
        {
            var ledger = Seeds(100000f);
            ledger.Add(Destroy(0.5 * Year, 5));
            ledger.Add(Destroy(0.5 * Year, 6, VabTower));
            ledger.Add(Repair(3 * Year, 9, 4000f));
            ledger.Add(Repair(4 * Year, 10, 0f, VabTower));
            var both = new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = true, RepairCost = 4000f },
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabTower, IsDestroyed = true, RepairCost = 1000f }
            };
            Assert.Equal("Repaired on D30 and D40 on timeline. You can repair earlier: you pay for it now, and no later repair is charged.",
                StockUiReservationPredicates.NoteFacilityRepair(IndexOf(ledger), both, 1 * Year, Fmt));
        }

        // Upgrade and Rebuild repair the building for free (ResetStructures), so a paid
        // covering repair still holds both: the walk would leave the recorded paid repair
        // uncharged.
        [Fact]
        public void APaidCoveringRepair_StillHoldsUpgradeAndRebuild()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, cost: 4000f);
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Down(), 1 * Year));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, Down(), 1 * Year));
            var up = StockUiDecorationQuery.ForFacilityMenu(index, 1 * Year, Vab, Down(), false, Fmt);
            Assert.True(up.Marked && up.Blocked);
            Assert.Null(up.Note);
        }

        // A free covering repair (no upgrade ahead) still holds the Rebuild, but not the
        // Upgrade (owner ruling 2026-12-08): it moves no money, so the upgrade's reset repairs
        // the building now and the walk finds it intact at the later repair.
        [Fact]
        public void AFreeCoveringRepair_HoldsTheRebuild_ButLeavesTheUpgradeWithTheNote()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed, cost: 0f);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, Vab, Down(), 1 * Year));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, Down(), 1 * Year));
            var up = StockUiDecorationQuery.ForFacilityMenu(index, 1 * Year, Vab, Down(), false, Fmt);
            Assert.False(up.Marked || up.Blocked);
            Assert.Equal("Repaired on D30 on timeline at no cost. You can upgrade earlier: it repairs the building now, "
                + "and the later repair is then not counted.", up.Note);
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

        // catches: the Repair note naming a repair the walk does not count. After the early
        // repair the building is wrecked again with no ledger row yet, so the committed repair
        // covers it in the index while the walk still finds the building intact there.
        [Fact]
        public void DestroyedAgainBeforeItsRowLands_TheNoteDoesNotNameTheNotCountedRepair()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            ledger.Add(Repair(1 * Year, 20, 4000f));

            double now = 1.5 * Year;
            var index = IndexOf(ledger);
            var covering = StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, Down(), now);
            Assert.Single(covering);
            Assert.Equal(committed.UT, covering[0].UT);
            Assert.True(covering[0].OwnedNotCounted);
            Assert.Empty(StockUiReservationPredicates.FacilityRepairsLeftToIntactRule(index, Down(), now));
            Assert.Null(StockUiReservationPredicates.NoteFacilityRepair(index, Down(), now, Fmt));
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
            // Past the repair nothing covers the building, so no note.
            Assert.Empty(StockUiReservationPredicates.CommittedRepairsCoveringFacility(IndexOf(ledger), Down(), 4 * Year));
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
        public void Backstop_APaidOrFreeRepair_IsAllowed_TheInfoLineSaysWhetherTheLaterRowIsFree()
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(3 * Year, 0, 4000f));

            FacilityRepairBlock.LogRepairAllowedForBuildings(Vab, Down());
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: '" + Vab + "'")
                && l.Contains("1 committed future repair(s) left to the intact rule")
                && l.Contains("first building='" + VabBuilding + "'") && l.Contains("laterRowFree=false"));

            Ledger.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            logLines.Clear();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            Ledger.AddAction(Destroy(0.5 * Year, 0));
            Ledger.AddAction(Repair(3 * Year, 0, 0f));
            FacilityRepairBlock.LogRepairAllowedForBuildings(Vab, Down());
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: '" + Vab + "'")
                && l.Contains("cost=0: ") && l.Contains("laterRowFree=true"));
            Assert.Empty(dialogs);
            // The allow line is the only thing the patch says.
            Assert.Single(logLines, l => l.Contains("[FacilityRepairPatch]"));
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
