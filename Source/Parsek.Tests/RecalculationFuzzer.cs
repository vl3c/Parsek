using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RecalculationFuzzerTests : IDisposable
    {
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();

        // Keep this count in sync with CreateAction's switch below so a new
        // GameActionType cannot land without an explicit fuzzer payload.
        private const int ExpectedGameActionTypeCount = 49;
        private readonly bool priorSuppressLogging;

        public RecalculationFuzzerTests()
        {
            priorSuppressLogging = ParsekLog.SuppressLogging;
            ParsekLog.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            modules.Register(new ContractsModule(), RecalculationModuleSet.ModuleTier.FirstTier);
        }

        public void Dispose()
        {
            RecalculationEngine.ResetSortActionsCallCountForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorSuppressLogging;
        }

        [Fact]
        public void GameActionType_EnumValueCount_Locked()
        {
            Assert.Equal(ExpectedGameActionTypeCount, Enum.GetValues(typeof(GameActionType)).Length);
        }

        [Theory]
        [InlineData(0x5EED)]
        [InlineData(0x5EEE)]
        [InlineData(0x5EEF)]
        [InlineData(0x5EF0)]
        public void DeterministicLedgerFuzzer_PrePassMutationMatchesSecondSortDecision(int seed)
        {
            var rng = new Random(seed);
            var seenTypes = new HashSet<GameActionType>();
            for (int iteration = 0; iteration < 2500; iteration++)
            {
                var actions = BuildActions(iteration, rng);
                foreach (var action in actions)
                    seenTypes.Add(action.Type);

                // Filtering a stable sort is the stable sort of the filtered rows, so one sorted
                // copy serves every prediction below.
                List<GameAction> sorted = AssertSortMatchesLinq(actions);

                double midTimeline = 500.0;
                double pastEnd = 20000.0;
                double preStart = -1.0;
                double?[] cutoffs = { null, midTimeline, pastEnd, preStart };
                for (int i = 0; i < cutoffs.Length; i++)
                {
                    int expectedSortCalls = ExpectedSortCalls(sorted, cutoffs[i]);
                    RecalculationEngine.ResetSortActionsCallCountForTesting();
                    RecalculationEngine.Recalculate(modules, actions, cutoffs[i]);
                    Assert.Equal(expectedSortCalls, RecalculationEngine.SortActionsCallCountForTesting);
                }
            }

            foreach (var type in allTypes)
                Assert.Contains(type, seenTypes);
        }

        private static List<GameAction> AssertSortMatchesLinq(List<GameAction> actions)
        {
            List<GameAction> expected = SortForPrediction(actions);

            var actual = RecalculationEngine.SortActions(actions);
            Assert.True(expected.SequenceEqual(actual));
            return expected;
        }

        private static int ExpectedSortCalls(List<GameAction> sorted, double? cutoff)
        {
            // Mirrors RecalculationEngine's cutoff filtering and projection horizon.
            // If those production rules change, update this predictor in the same PR.
            if (!cutoff.HasValue)
                return 1 + (WouldContractsPrePassMutate(sorted, null) ? 1 : 0);

            int projectionCalls = 1 + (WouldContractsPrePassMutate(
                sorted,
                ComputeProjectionHorizon(sorted)) ? 1 : 0);

            var effective = new List<GameAction>(sorted.Count);
            double cutoffValue = cutoff.Value;
            for (int i = 0; i < sorted.Count; i++)
            {
                var action = sorted[i];
                if (RecalculationEngine.IsSeedType(action.Type) || action.UT <= cutoffValue)
                    effective.Add(action);
            }

            int liveCalls = 1 + (WouldContractsPrePassMutate(
                effective,
                cutoffValue) ? 1 : 0);

            return projectionCalls + liveCalls;
        }

        private static bool WouldContractsPrePassMutate(List<GameAction> sorted, double? walkNowUT)
        {
            if (sorted == null || sorted.Count == 0)
                return false;

            var tracked = new Dictionary<string, GameAction>();
            for (int i = 0; i < sorted.Count; i++)
            {
                var action = sorted[i];
                switch (action.Type)
                {
                    case GameActionType.ContractAccept:
                        if (!double.IsNaN(action.DeadlineUT) && action.ContractId != null)
                            tracked[action.ContractId] = action;
                        break;
                    case GameActionType.ContractComplete:
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        if (action.ContractId != null)
                            tracked.Remove(action.ContractId);
                        break;
                }
            }

            double nowUT = walkNowUT ?? sorted[sorted.Count - 1].UT;
            foreach (var pair in tracked)
            {
                if (pair.Value.DeadlineUT <= nowUT)
                    return true;
            }

            return false;
        }

        private static List<GameAction> SortForPrediction(List<GameAction> actions)
        {
            return actions
                .OrderBy(a => a.UT)
                .ThenBy(a => RecalculationEngine.IsEarningType(a.Type) ? 0 : 1)
                .ThenBy(a => a.Sequence)
                .ToList();
        }

        private static double ComputeProjectionHorizon(List<GameAction> actions)
        {
            double horizon = 0.0;
            bool hasValue = false;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null)
                    continue;

                if (!hasValue || action.UT > horizon)
                {
                    horizon = action.UT;
                    hasValue = true;
                }

                if (action.Type == GameActionType.ContractAccept
                    && !double.IsNaN(action.DeadlineUT)
                    && !ContractsModule.IsImplausibleContractDeadline(action.DeadlineUT, action.UT)
                    && action.DeadlineUT > horizon)
                {
                    horizon = action.DeadlineUT;
                }
            }

            return horizon;
        }

        private static readonly GameActionType[] allTypes =
            Enum.GetValues(typeof(GameActionType)).Cast<GameActionType>().ToArray();

        private static List<GameAction> BuildActions(int iteration, Random rng)
        {
            var actions = new List<GameAction>
            {
                new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
                new GameAction { UT = 0.0, Type = GameActionType.ScienceInitial, InitialScience = 50f },
                new GameAction { UT = 0.0, Type = GameActionType.ReputationInitial, InitialReputation = 10f }
            };

            for (int i = 0; i < allTypes.Length; i++)
            {
                double ut = 10.0 + rng.Next(0, 1000);
                actions.Add(CreateAction(allTypes[i], ut, i, iteration));
            }

            AddHandSeededScenario(actions, iteration);
            return actions;
        }

        private static void AddHandSeededScenario(List<GameAction> actions, int iteration)
        {
            if ((iteration & 1) == 0)
            {
                actions.Add(new GameAction
                {
                    UT = 100.0,
                    Type = GameActionType.ContractAccept,
                    ContractId = "expired-open-" + iteration,
                    DeadlineUT = 150f,
                    FundsPenalty = 250f,
                    RepPenalty = 1f
                });
                actions.Add(new GameAction
                {
                    UT = 200.0,
                    Type = GameActionType.FundsEarning,
                    FundsAwarded = 1f
                });
            }
            else
            {
                string contractId = "resolved-" + iteration;
                actions.Add(new GameAction
                {
                    UT = 100.0,
                    Type = GameActionType.ContractAccept,
                    ContractId = contractId,
                    DeadlineUT = 150f,
                    FundsPenalty = 250f,
                    RepPenalty = 1f
                });
                actions.Add(new GameAction
                {
                    UT = 125.0,
                    Type = GameActionType.ContractComplete,
                    ContractId = contractId,
                    FundsReward = 10f
                });
            }
        }

        private static GameAction CreateAction(GameActionType type, double ut, int sequence, int iteration)
        {
            var action = new GameAction
            {
                UT = ut,
                Type = type,
                Sequence = sequence,
                RecordingId = "rec-" + iteration
            };

            switch (type)
            {
                case GameActionType.ScienceEarning:
                    action.SubjectId = "subject-" + iteration + "-" + sequence;
                    action.ScienceAwarded = 5f;
                    action.SubjectMaxValue = 50f;
                    break;
                case GameActionType.ScienceSpending:
                    action.NodeId = "node-" + iteration;
                    action.Cost = 4f;
                    break;
                // The two strategy currency-conversion legs. Payloads given
                // explicitly rather than left to fall through with a zero magnitude:
                // ScienceModule no-ops a non-positive row on both, so a zero payload
                // would fuzz nothing.
                case GameActionType.StrategyScienceDebit:
                    action.Cost = 3f;
                    action.ConversionSource = (iteration % 2 == 0)
                        ? StrategyConversionSource.Exchanger
                        : StrategyConversionSource.Converter;
                    break;
                case GameActionType.StrategyScienceCredit:
                    action.ScienceAwarded = 3f;
                    break;
                case GameActionType.ScienceLabEarning:
                    action.ScienceAwarded = 4f;
                    action.Method = iteration % 2 == 0 ? ScienceMethod.Transmitted : ScienceMethod.Recovered;
                    break;
                case GameActionType.FundsEarning:
                    action.FundsAwarded = 100f;
                    break;
                case GameActionType.FundsSpending:
                    action.FundsSpent = 25f;
                    break;
                case GameActionType.MilestoneAchievement:
                    action.MilestoneId = "milestone-" + iteration + "-" + sequence;
                    action.MilestoneFundsAwarded = 10f;
                    break;
                case GameActionType.ContractAccept:
                    action.ContractId = "generic-contract-" + iteration + "-" + sequence;
                    action.DeadlineUT = float.NaN;
                    action.AdvanceFunds = 5f;
                    action.FundsPenalty = 20f;
                    break;
                case GameActionType.ContractComplete:
                    action.ContractId = "complete-contract-" + iteration + "-" + sequence;
                    action.FundsReward = 15f;
                    action.ScienceReward = 1f;
                    action.RepReward = 1f;
                    break;
                case GameActionType.ContractParameterComplete:
                    action.ContractId = "complete-contract-" + iteration + "-" + sequence;
                    action.ContractParameterId = (sequence % 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    action.FundsReward = 20f;
                    action.ScienceReward = 1f;
                    action.RepReward = 1f;
                    break;
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    action.ContractId = "terminal-contract-" + iteration + "-" + sequence;
                    action.FundsPenalty = 10f;
                    action.RepPenalty = 1f;
                    break;
                case GameActionType.ReputationEarning:
                    action.NominalRep = 2f;
                    break;
                case GameActionType.ReputationPenalty:
                    action.NominalPenalty = 2f;
                    break;
                case GameActionType.KerbalAssignment:
                    action.KerbalName = "Jebediah Kerman";
                    action.KerbalRole = "Pilot";
                    action.KerbalEndStateField = (iteration % 3 == 0)
                        ? KerbalEndState.Dead
                        : KerbalEndState.Recovered;
                    break;
                case GameActionType.KerbalHire:
                case GameActionType.KerbalRescue:
                case GameActionType.KerbalStandIn:
                case GameActionType.KerbalDismissal:
                    action.KerbalName = "Kerbal " + iteration;
                    action.KerbalRole = "Engineer";
                    break;
                case GameActionType.KerbalRecovered:
                    action.KerbalName = "Jebediah Kerman";
                    action.KerbalRole = "Pilot";
                    break;
                case GameActionType.VesselRecovered:
                case GameActionType.VesselTerminated:
                    action.RecoveredVesselName = "Jumping Flea " + iteration;
                    action.RecoveredVesselPid = 100000u + (uint)iteration;
                    break;
                case GameActionType.VesselDamaged:
                    action.LostPartUids = new List<uint> { 100000u + (uint)iteration, 200000u + (uint)iteration };
                    goto case GameActionType.VesselDestroyed;
                case GameActionType.VesselDestroyed:
                    action.RecoveredVesselName = "Mun Base " + iteration;
                    action.RecoveredVesselPid = 100000u + (uint)iteration;
                    action.LostRecordingId = "rec-lost-" + iteration;
                    action.LostVesselGuid = "0123456789abcdef0123456789abcdef";
                    break;
                case GameActionType.MilestoneRecordReached:
                    action.MilestoneId = "RecordsDepth";
                    action.MilestoneRecordReach = 0.5 + (iteration % 3);
                    break;
                case GameActionType.ModProgress:
                    action.ModId = "SCANsat";
                    action.ModSubject = iteration % 2 == 0 ? "Mun" : "Minmus";
                    action.ModPayload = "p" + iteration;
                    action.ModProgressClear = iteration % 5 == 0;
                    break;
                case GameActionType.MilestoneKindAchieved:
                    action.MilestoneId = "Mun/Flyby";
                    action.MilestoneKind = iteration % 2 == 0 ? "manned" : "unmanned";
                    break;
                case GameActionType.VesselEnded:
                    action.EndedVesselName = "Jumping Flea " + iteration;
                    action.EndCause = iteration % 2 == 0 ? VesselEndCause.Destroyed : VesselEndCause.Deleted;
                    break;
                case GameActionType.ResourceScanUnlocked:
                    action.ScanBodyName = "Minmus";
                    action.ScanBiomeName = iteration % 2 == 0 ? null : "Highlands";
                    break;
                case GameActionType.FacilityUpgrade:
                case GameActionType.FacilityDestruction:
                case GameActionType.FacilityRepair:
                    action.FacilityId = "LaunchPad";
                    action.ToLevel = 2;
                    action.FacilityCost = 100f;
                    break;
                case GameActionType.StrategyActivate:
                case GameActionType.StrategyDeactivate:
                    action.StrategyId = "strategy-" + iteration;
                    action.SourceResource = StrategyResource.Funds;
                    action.TargetResource = StrategyResource.Science;
                    action.Commitment = 0.25f;
                    action.SetupCost = 5f;
                    break;
                case GameActionType.FundsInitial:
                    action.InitialFunds = 10000f;
                    break;
                case GameActionType.ScienceInitial:
                    action.InitialScience = 50f;
                    break;
                case GameActionType.ReputationInitial:
                    action.InitialReputation = 10f;
                    break;
                case GameActionType.KerbalExperience:
                    action.KerbalName = "Fuzz Kerman " + iteration;
                    action.KerbalRole = "Pilot";
                    action.KerbalCareerEntries = KerbalCareerLogEntry.FormatSet(
                        new List<KerbalCareerLogEntry>
                        {
                            new KerbalCareerLogEntry(iteration % 4, "Orbit", "Kerbin"),
                            new KerbalCareerLogEntry(iteration % 4, "Recover", ""),
                        });
                    break;
                case GameActionType.StockPoolAdjustment:
                    action.AdjustmentPool = (StockPool)(iteration % 3);
                    action.AdjustmentAmount = (iteration % 2 == 0 ? 1.0 : -1.0) * (iteration % 7);
                    break;
            }

            return action;
        }
    }
}
