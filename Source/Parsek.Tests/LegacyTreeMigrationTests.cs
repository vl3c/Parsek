using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Covers the <see cref="LedgerOrchestrator.IsResourceImpactingAction"/> classifier.
    ///
    /// <para>The pre-reset Phase A legacy tree-resource residual migration this file
    /// once covered was removed with the schema generation 3 clean-slate reset; the
    /// only surviving member it tested is the resource-impacting classifier, which is
    /// still live (it is part of the general ledger machinery).</para>
    /// </summary>
    [Collection("Sequential")]
    public class LegacyTreeMigrationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LegacyTreeMigrationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = false;
        }

        // ================================================================
        // IsResourceImpactingAction classifier: exhaustive Theory over every
        // GameActionType value. Forces a code review when a new enum value is
        // added — the default-false branch in the classifier would otherwise
        // silently exclude new action types.
        // ================================================================

        [Theory]
        [InlineData(GameActionType.ScienceEarning,       true)]
        [InlineData(GameActionType.ScienceSpending,      true)]
        [InlineData(GameActionType.FundsEarning,         true)]
        [InlineData(GameActionType.FundsSpending,        true)]
        [InlineData(GameActionType.MilestoneAchievement, true)]
        [InlineData(GameActionType.ContractAccept,       true)]
        [InlineData(GameActionType.ContractComplete,     true)]
        [InlineData(GameActionType.ContractParameterComplete, true)]
        [InlineData(GameActionType.ContractFail,         true)]
        [InlineData(GameActionType.ContractCancel,       true)]
        [InlineData(GameActionType.ReputationEarning,    true)]
        [InlineData(GameActionType.ReputationPenalty,    true)]
        [InlineData(GameActionType.KerbalHire,           true)]
        [InlineData(GameActionType.FacilityUpgrade,      true)]
        [InlineData(GameActionType.FacilityRepair,       true)]
        [InlineData(GameActionType.StrategyActivate,     true)]
        [InlineData(GameActionType.KerbalAssignment,     false)]
        [InlineData(GameActionType.KerbalRescue,         false)]
        [InlineData(GameActionType.KerbalDismissal,      false)]
        [InlineData(GameActionType.KerbalStandIn,        false)]
        [InlineData(GameActionType.FacilityDestruction,  false)]
        [InlineData(GameActionType.StrategyDeactivate,   false)]
        [InlineData(GameActionType.FundsInitial,         false)]
        [InlineData(GameActionType.ScienceInitial,       false)]
        [InlineData(GameActionType.ReputationInitial,    false)]
        // Route rows: supply routes carry no money (todo LOGISTICS-WITHOUT-MONEY), so
        // no route type moves a funds / science / reputation pool. RouteRecoveryCredited
        // is a reserved type nothing writes; such a row is kept verbatim as unreadable.
        [InlineData(GameActionType.RouteDispatched,      false)]
        [InlineData(GameActionType.RouteCargoDebited,    false)]
        [InlineData(GameActionType.RouteCargoDelivered,  false)]
        [InlineData(GameActionType.RoutePaused,          false)]
        [InlineData(GameActionType.RouteEndpointLost,    false)]
        [InlineData(GameActionType.RouteRecoveryCredited, false)]
        // RouteCargoPickedUp (logistics M3, design D6): the per-window pickup debit
        // moves no funds pool and no resource module consumes it (the physical
        // removal is live at emit, reverted by the rewind quicksave), so it mirrors
        // RouteCargoDelivered and stays false.
        [InlineData(GameActionType.RouteCargoPickedUp,   false)]
        // RouteResumed (route-timeline events): a scheduler state flip like
        // RoutePaused; moves no resource pool.
        [InlineData(GameActionType.RouteResumed,         false)]
        // KerbalExperience (P9a): kerbal XP is DERIVED from the career log, not paid
        // out of any pool, so it moves no funds/science/reputation and never enters a
        // resource reconciliation. It IS supersede-tombstone eligible - a different
        // axis - so this false is not "the merge ignores it".
        [InlineData(GameActionType.KerbalExperience,     false)]
        // StrategyScienceDebit (STRATEGY-SCIENCE-CONVERSION-LEAK): the science INPUT leg
        // of a stock currency-exchange strategy. ScienceModule debits the pool by Cost,
        // so it moves a resource exactly like a ScienceSpending - true.
        [InlineData(GameActionType.StrategyScienceDebit, true)]
        // StrategyScienceCredit: the science OUTPUT leg of a stock CurrencyConverter
        // strategy. ScienceModule credits the pool by ScienceAwarded, so it moves a
        // resource exactly like a ScienceEarning - true.
        [InlineData(GameActionType.StrategyScienceCredit, true)]
        // KerbalRecovered (KERBAL-ABOARD-RESERVATION-OUTLIVES-THE-REAL-VESSEL): bounds a
        // crew reservation at a real-vessel recovery; moves no pool.
        [InlineData(GameActionType.KerbalRecovered,      false)]
        // VesselRecovered (SPAWNED-VESSEL-RECOVERED-OUTSIDE-FLIGHT-RESPAWNS-ON-SANDBOX):
        // spawn evidence for a recovered recording; moves no pool.
        [InlineData(GameActionType.VesselRecovered,      false)]
        // VesselTerminated (SPAWNED-VESSEL-TERMINATED-RESPAWNS): spawn evidence for a
        // terminated recording; moves no pool.
        [InlineData(GameActionType.VesselTerminated,     false)]
        // VesselDestroyed (S2-G1): spawn evidence for a ship another flight destroyed; no pool moves.
        [InlineData(GameActionType.VesselDestroyed,      false)]
        // VesselDamaged (S2-G1): the parts such a ship lost and stands on; no pool moves.
        [InlineData(GameActionType.VesselDamaged,        false)]
        // MilestoneKindAchieved (REPLAY-MANNED-UPGRADE-LOST): a progress node's crew kind; no pool moves.
        [InlineData(GameActionType.MilestoneKindAchieved, false)]
        // MilestoneRecordReached (REPLAY-RECORD-UNPAID-REACH-LOST): an unpaid world record; no pool moves.
        [InlineData(GameActionType.MilestoneRecordReached, false)]
        // VesselEnded (A2 race fact): a vessel's end outside a recording; moves no pool.
        [InlineData(GameActionType.VesselEnded,          false)]
        // ModProgress (MOD-PROGRESS-RETURNS-ON-ITS-DATE): another mod's own progress; no pool moves.
        [InlineData(GameActionType.ModProgress, false)]
        // RouteHeld: records that a route's run was held; moves no pool.
        [InlineData(GameActionType.RouteHeld,            false)]
        // ResourceScanUnlocked (RESOURCE-SCAN-UNLOCKS-NOT-LEDGERED): flips stock scan
        // state; moves no pool.
        [InlineData(GameActionType.ResourceScanUnlocked, false)]
        // ScienceLabEarning (LAB-SCIENCE-NEVER-LEDGERED): credits the science pool.
        [InlineData(GameActionType.ScienceLabEarning,    true)]
        // StockPoolAdjustment (committed-value rule phase 2): the drawdown guard's
        // measured leak, moves one pool by its amount.
        [InlineData(GameActionType.StockPoolAdjustment,  true)]
        public void IsResourceImpactingAction_Theory(GameActionType type, bool expected)
        {
            Assert.Equal(expected, LedgerOrchestrator.IsResourceImpactingAction(type));
        }

        /// <summary>
        /// Pins the enum surface: if a new <see cref="GameActionType"/> value is added,
        /// the InlineData in <c>IsResourceImpactingAction_Theory</c> must be extended
        /// to match. This check fails loudly when it isn't — preventing a silent
        /// default-false exclusion.
        /// </summary>
        [Fact]
        public void IsResourceImpactingAction_Theory_CoversEveryEnumValue()
        {
            var attrs = typeof(LegacyTreeMigrationTests)
                .GetMethod(nameof(IsResourceImpactingAction_Theory))
                .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
                .Cast<InlineDataAttribute>();

            var covered = new HashSet<GameActionType>();
            foreach (var a in attrs)
            {
                covered.Add((GameActionType)a.GetData(null).First()[0]);
            }

            var all = Enum.GetValues(typeof(GameActionType)).Cast<GameActionType>().ToList();
            var missing = all.Where(t => !covered.Contains(t)).ToList();

            Assert.True(missing.Count == 0,
                $"IsResourceImpactingAction_Theory InlineData is missing entries for: " +
                $"[{string.Join(", ", missing)}]. Add them with the correct expected value " +
                "and update LedgerOrchestrator.IsResourceImpactingAction's switch.");
        }
    }
}
