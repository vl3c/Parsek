using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-06 (todo FACILITY-UPGRADE-EARLIER-THAN-COMMITTED): after a rewind
    /// the player may upgrade a building earlier than the timeline does, paid from free money
    /// now; the later committed upgrade of a level the walk then owns stays on the timeline,
    /// not counted and never charged. Each cell drives the stock-button predicate the Upgrade
    /// reads (<see cref="StockUiReservationPredicates.IsFacilityUpgradeBlocked(CommittedFutureIndex, string,
    /// IEnumerable{FacilityRepairCapture.BuildingRepairInput}, double)"/>) over the index the
    /// production build makes, then the walk (<see cref="RecalculationEngine"/>) over the same
    /// rows with the early purchase added, at the clock before and after the old date.
    ///
    /// <para>The worked example (design 14.4): 200k banked at year 1, a mission paying 400k at
    /// year 4, a 150k upgrade at year 4. After a rewind to year 1 the upgrade bought now leaves
    /// 50k; the mission at year 4 brings 450k; the old upgrade is not counted, so 450k, the
    /// same as the old timeline.</para>
    /// </summary>
    [Collection("Sequential")]
    public class FacilityUpgradeEarlierThanCommittedTests : IDisposable
    {
        private const string Vab = "SpaceCenter/VehicleAssemblyBuilding";
        private const string VabBuilding = "SpaceCenter/VehicleAssemblyBuilding/Facility/Building";
        private const double Year = 1000.0;

        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly List<string> logLines = new List<string>();

        public FacilityUpgradeEarlierThanCommittedTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Helpers
        // ================================================================

        private sealed class Walk
        {
            internal readonly MilestonesModule Milestones = new MilestonesModule();
            internal readonly ContractsModule Contracts = new ContractsModule();
            internal readonly ScienceModule Science = new ScienceModule();
            internal readonly FundsModule Funds = new FundsModule();
            internal readonly ReputationModule Rep = new ReputationModule();
            internal readonly FacilitiesModule Facilities = new FacilitiesModule();
        }

        // Production tiers (LedgerOrchestrator.Initialize), the subset purchases touch.
        private Walk WalkTo(List<GameAction> actions, double? cutoff = null)
        {
            modules.Clear();
            var w = new Walk();
            modules.Register(w.Milestones, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Contracts, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(w.Rep, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(w.Facilities, RecalculationModuleSet.ModuleTier.Facilities);
            RecalculationEngine.Recalculate(modules, actions, cutoff);
            return w;
        }

        private static List<GameAction> Seeds(float funds)
        {
            return new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = funds },
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 0f },
                new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 0f },
            };
        }

        private static GameAction Mission(double ut, long cseq, float funds)
        {
            return new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.ContractComplete, FundsAwarded = funds
            };
        }

        private static GameAction Upgrade(double ut, long cseq, int toLevel, float cost)
        {
            return new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.FacilityUpgrade,
                FacilityId = Vab, ToLevel = toLevel, FacilityCost = cost
            };
        }

        private static GameAction Rebuild(double ut, long cseq, int toLevel, float cost)
        {
            var a = Upgrade(ut, cseq, toLevel, cost);
            a.FacilityDowngrade = true;
            return a;
        }

        private static List<FacilityRepairCapture.BuildingRepairInput> Intact() =>
            new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = false, RepairCost = 4000f }
            };

        private static CommittedFutureIndex IndexOf(List<GameAction> ledger)
        {
            return CommittedFutureIndex.Build(ledger, id => true, id => null, null);
        }

        private static bool UpgradeHeld(List<GameAction> ledger, double now)
        {
            return StockUiReservationPredicates.IsFacilityUpgradeBlocked(IndexOf(ledger), Vab, Intact(), now);
        }

        private static bool RebuildHeld(List<GameAction> ledger, double now)
        {
            return StockUiReservationPredicates.IsFacilityRebuildBlocked(IndexOf(ledger), Vab, Intact(), now);
        }

        /// <summary>The worked example's old timeline: 200k at year 0, the mission (+400k) and
        /// the 150k upgrade to level 2 both at year 4, captured in that order.</summary>
        private static List<GameAction> OldTimeline(out GameAction committedUpgrade)
        {
            var ledger = Seeds(200000f);
            ledger.Add(Mission(4 * Year, 10, 400000f));
            committedUpgrade = Upgrade(4 * Year, 11, 2, 150000f);
            ledger.Add(committedUpgrade);
            return ledger;
        }

        // ================================================================
        // The ruling
        // ================================================================

        // catches: the old Upgrade block, and a walk that charges both the early purchase and
        // the old row (or applies the old row and dips the level).
        [Fact]
        public void OneLevelBoughtEarly_IsAllowed_ChargedOnce_AndTheOldRowIsNotCounted()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);

            // After the rewind to year 1 the old upgrade is ahead: Upgrade is free, Rebuild is held.
            Assert.False(UpgradeHeld(ledger, 1 * Year));
            Assert.True(RebuildHeld(ledger, 1 * Year));
            Assert.Equal(1, StockUiReservationPredicates.FacilityUpgradesLeftToPurchaseRule(IndexOf(ledger), Vab, 1 * Year));
            // Free money now: the reserved floor still counts the old upgrade (the money
            // reserved for it cannot pay for the early one): min(200k, 200k + 400k - 150k).
            Assert.Equal(200000.0, WalkTo(ledger, 1 * Year).Funds.GetAvailableFunds(), 3);

            // The player buys level 2 now: a new row, captured after the old one.
            var early = Upgrade(1 * Year, 20, 2, 150000f);
            ledger.Add(early);

            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));
            // 200k - 150k + 400k, the same as the old timeline (200k + 400k - 150k).
            Assert.Equal(450000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Contains(logLines, l => l.Contains("FacilityUpgrade not charged: facility '" + Vab + "' level 2")
                && l.Contains("is already owned"));
            Assert.Contains(logLines, l => l.Contains("[Facilities]") && l.Contains("Upgrade not applied")
                && l.Contains("toLevel=2") && l.Contains("level stays 2"));

            // On the clock: 50k from the purchase to the old date, the level 2 throughout.
            w = WalkTo(ledger, 1 * Year);
            Assert.Equal(50000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));
            w = WalkTo(ledger, 4 * Year - 1);
            Assert.Equal(50000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));
            w = WalkTo(ledger, 4 * Year);
            Assert.Equal(450000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));

            // The old row stays in the index as a holder of the Rebuild; the Upgrade stays free.
            Assert.False(UpgradeHeld(ledger, 2 * Year));
            Assert.True(RebuildHeld(ledger, 2 * Year));
        }

        // catches: a reserved floor that lets the money reserved for the later upgrade pay for
        // the early one (the free money now is what is left with the old upgrade still counted).
        [Fact]
        public void TheMoneyReservedForTheOldUpgrade_IsNotFreeMoneyNow()
        {
            var ledger = Seeds(200000f);
            ledger.Add(Upgrade(4 * Year, 11, 2, 150000f));

            Assert.False(UpgradeHeld(ledger, 1 * Year));
            // The click reservation reads this floor: 50k free, so a 150k upgrade now is refused
            // by the money check (ClickReservationGate), not by the committed-row block.
            Assert.Equal(50000.0, WalkTo(ledger, 1 * Year).Funds.GetAvailableFunds(), 3);
        }

        [Fact]
        public void TwoCommittedLevels_TheFirstBoughtEarly_TheSecondStillCharges()
        {
            var ledger = Seeds(200000f);
            ledger.Add(Mission(4 * Year, 10, 400000f));
            var to2 = Upgrade(4 * Year, 11, 2, 150000f);
            var to3 = Upgrade(5 * Year, 12, 3, 300000f);
            ledger.Add(to2);
            ledger.Add(to3);

            Assert.False(UpgradeHeld(ledger, 1 * Year));
            var early = Upgrade(1 * Year, 20, 2, 150000f);
            ledger.Add(early);

            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.False(to2.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, to2.NotCountedReason);
            Assert.True(to3.Effective);
            Assert.Equal(3, w.Facilities.GetFacilityLevel(Vab));
            // 200k - 150k + 400k - 300k = 150k, the old timeline's 200k + 400k - 150k - 300k.
            Assert.Equal(150000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(2, WalkTo(ledger, 4.5 * Year).Facilities.GetFacilityLevel(Vab));
            // Upgrade still free with the level-3 row ahead (an ordinary numbered upgrade).
            Assert.False(UpgradeHeld(ledger, 1 * Year + 1));
        }

        [Fact]
        public void BothCommittedLevelsBoughtEarly_NeitherOldRowCharges()
        {
            var ledger = Seeds(600000f);
            ledger.Add(Mission(4 * Year, 10, 400000f));
            var to2 = Upgrade(4 * Year, 11, 2, 150000f);
            var to3 = Upgrade(5 * Year, 12, 3, 300000f);
            ledger.Add(to2);
            ledger.Add(to3);

            ledger.Add(Upgrade(1 * Year, 20, 2, 150000f));
            Assert.False(UpgradeHeld(ledger, 1.2 * Year));
            ledger.Add(Upgrade(1.5 * Year, 21, 3, 300000f));

            var w = WalkTo(ledger);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, to2.NotCountedReason);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, to3.NotCountedReason);
            Assert.Equal(3, w.Facilities.GetFacilityLevel(Vab));
            // 600k - 150k - 300k + 400k = 550k, the old timeline's 600k + 400k - 150k - 300k.
            Assert.Equal(550000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(3, WalkTo(ledger, 4.5 * Year).Facilities.GetFacilityLevel(Vab));
        }

        // catches: a second rewind to before the early purchase reading both rows as owned,
        // or the early row as the not-counted one.
        [Fact]
        public void ASecondRewindToBeforeTheEarlyPurchase_ChargesTheEarlyRowAtItsDate_AndUpgradeIsFreeAgain()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);
            var early = Upgrade(1 * Year, 20, 2, 150000f);
            ledger.Add(early);

            // Rewind 2 to year 0.5: both upgrade rows are ahead and numbered.
            double now = 0.5 * Year;
            var index = IndexOf(ledger);
            Assert.Equal(2, index.FutureEntries(CommittedFutureKind.FacilityUpgrade, Vab, now).Count);
            Assert.False(UpgradeHeld(ledger, now));
            Assert.True(RebuildHeld(ledger, now));
            // The committed row is owned by the early one (not counted), so the rule leaves
            // only the early row to the purchase state rule, and only it is named (Part C,
            // "not counted, not named"): the owned row keeps holding the Rebuild alone.
            Assert.Equal(1, StockUiReservationPredicates.FacilityUpgradesLeftToPurchaseRule(index, Vab, now));
            var owned = index.FutureEntries(CommittedFutureKind.FacilityUpgrade, Vab, now);
            Assert.False(owned[0].OwnedNotCounted);
            Assert.True(owned[1].OwnedNotCounted);
            Assert.Equal("Upgraded to level 2 on D10 on timeline. You can upgrade earlier: "
                + "the later upgrade is then not charged.",
                StockUiReservationPredicates.NoteFacilityUpgrade(index, Vab, null, now,
                    ut => "D" + ((long)(ut / 100.0)).ToString(System.Globalization.CultureInfo.InvariantCulture)));

            var w = WalkTo(ledger, now);
            Assert.Equal(200000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(1, w.Facilities.GetFacilityLevel(Vab));
            w = WalkTo(ledger, 1 * Year);
            Assert.True(early.Effective);
            Assert.Equal(50000.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));
            w = WalkTo(ledger);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(450000.0, w.Funds.GetRunningBalance(), 3);
        }

        // catches: the ruling changing a career that never rewinds.
        [Fact]
        public void ANeverRewoundCareer_IsUnchanged()
        {
            GameAction committed;
            var ledger = OldTimeline(out committed);

            Assert.Empty(PurchaseStateRule.CollectAlreadyOwned(ledger));
            var w = WalkTo(ledger);
            Assert.True(committed.Effective);
            Assert.Equal(2, w.Facilities.GetFacilityLevel(Vab));
            Assert.Equal(450000.0, w.Funds.GetRunningBalance(), 3);
            // Past the last row nothing is ahead, so nothing holds either button.
            Assert.False(UpgradeHeld(ledger, 5 * Year));
            Assert.False(RebuildHeld(ledger, 5 * Year));
        }

        // Rule 2: a committed Rebuild ahead holds the Upgrade (an upgrade now could take the
        // facility past the level the Rebuild starts from).
        [Fact]
        public void ACommittedRebuildAhead_HoldsTheUpgrade()
        {
            var ledger = Seeds(500000f);
            ledger.Add(Upgrade(2 * Year, 10, 2, 150000f));
            ledger.Add(Rebuild(4 * Year, 11, 1, 50000f));

            Assert.True(UpgradeHeld(ledger, 3 * Year));
            Assert.True(UpgradeHeld(ledger, 1 * Year));
            Assert.False(UpgradeHeld(ledger, 4 * Year));
        }

        // Rule 3: an upgrade row with no capture number is never judged by the walk, so buying
        // its level earlier would charge twice; it still holds the Upgrade.
        [Theory]
        [InlineData(0L)]
        [InlineData(CaptureSequence.Unsequenced)]
        public void AnUnnumberedUpgradeAhead_HoldsTheUpgrade_BecauseTheWalkWouldChargeBoth(long cseq)
        {
            var ledger = Seeds(500000f);
            var old = Upgrade(4 * Year, cseq, 2, 150000f);
            ledger.Add(old);
            Assert.True(UpgradeHeld(ledger, 1 * Year));

            // Why: were the click let through, the walk would charge both.
            var early = Upgrade(1 * Year, 20, 2, 150000f);
            ledger.Add(early);
            var w = WalkTo(ledger);
            Assert.True(old.Effective);
            Assert.Equal(500000.0 - 300000.0, w.Funds.GetRunningBalance(), 3);
        }

        // Rule 4: a committed repair covering the current destruction holds the Upgrade (stock's
        // free ResetStructures would repair it now).
        [Fact]
        public void ACoveringRepairAhead_HoldsTheUpgrade_EvenBesideAnOrdinaryUpgrade()
        {
            var ledger = Seeds(500000f);
            ledger.Add(new GameAction { UT = 0.5 * Year, CaptureSequence = 5, Type = GameActionType.FacilityDestruction, FacilityId = VabBuilding });
            ledger.Add(new GameAction { UT = 3 * Year, CaptureSequence = 9, Type = GameActionType.FacilityRepair, FacilityId = VabBuilding, FacilityCost = 4000f });
            ledger.Add(Upgrade(4 * Year, 11, 2, 150000f));
            var down = new List<FacilityRepairCapture.BuildingRepairInput>
            {
                new FacilityRepairCapture.BuildingRepairInput { BuildingId = VabBuilding, IsDestroyed = true, RepairCost = 4000f }
            };

            Assert.True(StockUiReservationPredicates.IsFacilityUpgradeBlocked(IndexOf(ledger), Vab, down, 1 * Year));
            Assert.False(StockUiReservationPredicates.IsFacilityUpgradeBlocked(IndexOf(ledger), Vab, Intact(), 1 * Year));
        }

        // ================================================================
        // Mirror check: capacity readers with the live level above an owned row
        // ================================================================

        // catches: a slot forecast that reads an owned later upgrade row (to a level below the
        // one the player bought early) as a level change down.
        [Theory]
        [InlineData(3, 2)]
        [InlineData(3, 3)]
        [InlineData(2, 2)]
        public void SlotLimit_ALaterOwnedUpgradeBelowTheLiveLevel_NeverLowersTheLimit(int liveLevel, int rowLevel)
        {
            Func<int, int> slots = level => level * 3;
            var owned = new CommittedFutureEntry(CommittedFutureKind.FacilityUpgrade,
                ContractSlotReservation.MissionControlFacilityId, 4 * Year, null, null,
                facilityToLevel: rowLevel, captureSequence: 11);
            long limit = slots(liveLevel);
            Assert.Equal(limit, ContractSlotReservation.LimitAfterLevelChange(limit, owned, slots));

            // A Rebuild still sets the lower level's limit (unchanged).
            var rebuild = new CommittedFutureEntry(CommittedFutureKind.FacilityUpgrade,
                ContractSlotReservation.MissionControlFacilityId, 4 * Year, null, null,
                facilityToLevel: 1, facilityDowngrade: true, captureSequence: 12);
            Assert.Equal(slots(1), ContractSlotReservation.LimitAfterLevelChange(limit, rebuild, slots));
        }
    }
}
