using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Second-tier reputation module. Simulates KSP's non-linear reputation curve
    /// to compute effective rep changes from nominal values.
    ///
    /// Reads Effective flags set by first-tier modules (Milestones, Contracts).
    /// Running rep starts at 0 and is updated by applying the gain or loss curve
    /// for each rep-affecting action in UT order.
    ///
    /// The curve replicates KSP's addReputation_granular algorithm:
    ///   - Split nominal delta into integer-sized steps
    ///   - Each step is multiplied by a curve-derived factor based on currentRep / repRange
    ///   - Gain curve: multiplier ~2.0x at rep=-1000, ~1.0x at rep=0, ~0.0x at rep=+1000
    ///   - Loss curve: multiplier ~0.0x at rep=-1000, ~1.0x at rep=0, ~2.0x at rep=+1000
    ///
    /// Pure computation — no KSP state access.
    /// Design doc: section 6 (Reputation Module).
    /// Curve keyframes: docs/dev/plans/game-actions-spike-findings.md (Spike A).
    /// </summary>
    internal class ReputationModule : IResourceModule, IStockPoolModule, IReservedFloorModule
    {
        private const string Tag = "Reputation";
        internal const float RepRange = 1000f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private float runningRep;

        /// <summary>
        /// True when a ReputationInitial action was processed during the current walk.
        /// When false, the module has no seed balance and patching should be skipped.
        /// </summary>
        private bool hasInitialSeed;

        /// <summary>Per row id, what the walk's dispatch moved the running reputation by,
        /// curve included (<see cref="IStockPoolModule.GetRowEffects"/>).</summary>
        private readonly Dictionary<string, double> rowEffects =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The reserved floor and the debt (committed-value rule plan section 2.3).</summary>
        private readonly ReservedFloorWalkState floorState = new ReservedFloorWalkState();

        /// <summary>Per row id, what stock paid beyond the walk effect (design 3.15 step 5,
        /// <see cref="IStockPoolModule.GetTakeBackDeltas"/>).</summary>
        private readonly Dictionary<string, double> takeBackDeltas =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The stock shadow's lead over the walk's running value: the take-back
        /// amounts so far in this walk (the shadow counts each duplicate at its captured
        /// amount).</summary>
        private double shadowDivergence;

        /// <summary>Stock's own reputation at a repeat (<see cref="StockShadowStart"/>).</summary>
        private readonly StockShadowStart shadowStart = new StockShadowStart(StockPool.Reputation);

        // ================================================================
        // IResourceModule
        // ================================================================

        /// <inheritdoc/>
        public void Reset()
        {
            float previousRep = runningRep;
            runningRep = 0f;
            hasInitialSeed = false;
            rowEffects.Clear();
            takeBackDeltas.Clear();
            shadowDivergence = 0.0;
            shadowStart.Reset(StockPoolReference.Reputation);
            floorState.Reset();
            ParsekLog.Verbose(Tag, $"Reset: runningRep {previousRep.ToString("F2", IC)} -> 0");
        }

        /// <inheritdoc/>
        public bool PrePass(System.Collections.Generic.List<GameAction> actions, double? walkNowUT = null)
        {
            // No pre-pass needed for reputation; walkNowUT is ignored.
            return false;
        }

        /// <inheritdoc/>
        public void ProcessAction(GameAction action)
        {
            if (action == null)
                return;
            float before = runningRep;
            Dispatch(action);

            // The reference's effect: the curve's, before the settle and any debt charge.
            double effect = (double)runningRep - (double)before;
            if (!string.IsNullOrEmpty(action.ActionId))
            {
                double prior;
                rowEffects.TryGetValue(action.ActionId, out prior);
                rowEffects[action.ActionId] = prior + effect;
            }

            double stockDelta = action.TakeBackRep != 0f && !action.InsideReputationSeed
                ? RecordTakeBack(action, effect)
                : 0.0;
            shadowStart.Note(action, effect + stockDelta);

            // Rule 4 (committed-value rule plan section 2.3): a loss with a committed cost
            // captured ahead of it stops at the reserved floor, the rest is a debt (post-curve
            // units). With none, reputation may go negative, as stock lets it.
            // A live-only cheat loss is applied as stock applied it, like an adjustment.
            bool exempt = IsReputationCostRow(action) || action.Type == GameActionType.StockPoolAdjustment
                || IsLiveOnlyLoss(action);
            double floor;
            if (!exempt && floorState.TryGetLossFloor(action, out floor))
            {
                double heldBack = floorState.Settle(action, runningRep, effect, floor);
                if (heldBack > 0.0)
                {
                    runningRep = (float)((double)runningRep + heldBack);
                    ParsekLog.VerboseRateLimited(Tag,
                        "floor-settle-" + (action.ActionId ?? action.Type.ToString()),
                        $"Floor settle: {action.Type} id={action.ActionId ?? "(none)"} " +
                        $"ut={action.UT.ToString("R", IC)} effect={effect.ToString("R", IC)} " +
                        $"floor={floor.ToString("R", IC)} heldBack={heldBack.ToString("R", IC)} " +
                        $"debt={floorState.Debt.ToString("R", IC)} runningRep={runningRep.ToString("R", IC)}");
                }
            }

            double charged = floorState.Charge(action, runningRep);
            if (charged > 0.0)
            {
                runningRep = (float)((double)runningRep - charged);
                ParsekLog.VerboseRateLimited(Tag,
                    "floor-charge-" + (action.ActionId ?? action.Type.ToString()),
                    $"Debt charge: {action.Type} id={action.ActionId ?? "(none)"} " +
                    $"ut={action.UT.ToString("R", IC)} charged={charged.ToString("R", IC)} " +
                    $"debt={floorState.Debt.ToString("R", IC)} runningRep={runningRep.ToString("R", IC)}");
            }
        }

        // ================================================================
        // IReservedFloorModule (committed-value rule plan section 2.3)
        // ================================================================

        /// <summary>A reputation cost row: a strategy's setup reputation.</summary>
        /// <summary>
        /// A reputation cost row (plan 2.3): a strategy's setup reputation, and the reputation
        /// INPUT leg of a strategy exchange (<see cref="ReputationPenaltySource.Strategy"/>,
        /// Bail-Out Grant; <see cref="ReputationPenaltySource.StrategyConverter"/>,
        /// Fundraising / Unpaid Research / the scaling operations), whose paired funds or
        /// science credit is paid in full: settling the leg would create value (review of
        /// 2deaaa3, blocker 2). Like the funds and science halves, never settled and counted
        /// in a need.
        /// </summary>
        internal static bool IsReputationCostRow(GameAction action)
        {
            if (action == null)
                return false;
            if (action.Type == GameActionType.StrategyActivate)
                return true;
            return action.Type == GameActionType.ReputationPenalty
                && (action.RepPenaltySource == ReputationPenaltySource.Strategy
                    || action.RepPenaltySource == ReputationPenaltySource.StrategyConverter);
        }

        /// <summary>A loss nobody reserves for (plan 2.3): crew-death, "other" and live-only
        /// cheat penalties.</summary>
        internal static bool IsFloorLimitedLoss(GameAction action)
        {
            return action != null && action.Type == GameActionType.ReputationPenalty
                && (action.RepPenaltySource == ReputationPenaltySource.KerbalDeath
                    || action.RepPenaltySource == ReputationPenaltySource.Other
                    || action.RepPenaltySource == ReputationPenaltySource.LiveOnly);
        }

        /// <summary>A live-only cheat reputation loss (owner ruling 2026-12-07): applied in full,
        /// never stopped at a reserved floor, as the pool adjustment it replaces was.</summary>
        internal static bool IsLiveOnlyLoss(GameAction action)
        {
            return action != null && action.Type == GameActionType.ReputationPenalty
                && action.RepPenaltySource == ReputationPenaltySource.LiveOnly;
        }

        /// <inheritdoc />
        public StockPool FloorPool => StockPool.Reputation;

        /// <inheritdoc />
        public void ClassifyFloorRow(GameAction action, out double delta, out bool isCost, out bool floorLimited)
        {
            delta = 0.0;
            if (action != null
                && (AffectsReputation(action.Type)
                    || (action.Type == GameActionType.StockPoolAdjustment
                        && action.AdjustmentPool == StockPool.Reputation)))
                delta = action.EffectiveRep;
            isCost = IsReputationCostRow(action) && delta < 0.0;
            floorLimited = IsFloorLimitedLoss(action);
        }

        /// <inheritdoc />
        public void SetReservedFloorPlan(ReservedFloorPlan plan)
        {
            floorState.Plan = plan;
        }

        /// <inheritdoc />
        public double GetOutstandingDebt()
        {
            return floorState.Debt;
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> GetRowEffects()
        {
            return rowEffects;
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> GetTakeBackDeltas()
        {
            return takeBackDeltas;
        }

        /// <summary>
        /// The stock shadow for one row (design 3.15 step 5): stock paid the take-back part's
        /// nominal reputation through its curve at stock's own reputation when it paid the row
        /// (<see cref="StockShadowStart"/>) after the row's credited part. Returns that
        /// take-back part. Reputation has no 0 clamp, as in stock.
        /// </summary>
        private double RecordTakeBack(GameAction action, double effect)
        {
            if (string.IsNullOrEmpty(action.ActionId))
                return 0.0;
            double shadowRep = shadowStart.Before(action.CaptureSequence, (double)runningRep - effect + shadowDivergence)
                + effect;
            // A live-only row holds what stock applied, so its take-back does too.
            double delta = IsAppliedAsStored(action)
                ? action.TakeBackRep
                : ApplyReputationCurve(action.TakeBackRep, (float)shadowRep).actualDelta;
            if (delta == 0.0)
                return 0.0;
            shadowDivergence += delta;
            double prior;
            takeBackDeltas.TryGetValue(action.ActionId, out prior);
            takeBackDeltas[action.ActionId] = prior + delta;
            ParsekLog.Verbose(Tag,
                $"Stock shadow: {action.Type} id={action.ActionId} ut={action.UT.ToString("R", IC)} " +
                $"walkEffect={effect.ToString("R", IC)} nominalTakeBack={action.TakeBackRep.ToString("R", IC)} " +
                $"shadowRep={shadowRep.ToString("R", IC)} takeBack={delta.ToString("R", IC)} " +
                $"(reputation; {action.TakeBackWitness ?? "no witness"})");
            return delta;
        }

        /// <summary>Pure: a live-only change read off stock's own pool, past the curve.</summary>
        private static bool IsAppliedAsStored(GameAction action)
        {
            return IsLiveOnlyLoss(action) || (action.Type == GameActionType.ReputationEarning
                && action.RepSource == ReputationSource.LiveOnly);
        }

        private void Dispatch(GameAction action)
        {
            // THE SEED SKIP, and it is a ROW-SET question rather than a per-type one. The
            // ReputationInitial seed is a single absolute figure; when it was read off the
            // LIVE pool that pool had already taken every reputation movement the commit
            // that captured it was filing, so applying those rows subtracts or adds the
            // same amount twice. The MODULE does not decide which rows those are: the
            // producer does, once, in production order
            // (ReputationSeedMembership.IsInsideReputationSeed) and stamps the answer on
            // the row. Deciding it here from UTs cannot work, because a rewind moves the
            // game clock backwards and the seed row is stamped UT=0.0 either way.
            //
            // Scoped to the REPUTATION leg by construction: a milestone or contract row
            // also carries funds and science, and those modules never read this flag.
            if (ReputationSeedMembership.ShouldSkipAsInsideSeed(
                    action.Type, action.InsideReputationSeed))
            {
                action.EffectiveRep = 0f;
                ParsekLog.Verbose(Tag,
                    $"Reputation row is inside the reputation seed " +
                    $"(type={action.Type}, recording={action.RecordingId ?? "null"}, " +
                    $"ut={action.UT.ToString("R", IC)}) - not re-applied");
                return;
            }

            switch (action.Type)
            {
                case GameActionType.ReputationEarning:
                    ProcessRepEarning(action);
                    break;

                case GameActionType.ReputationPenalty:
                    ProcessRepPenalty(action);
                    break;

                case GameActionType.MilestoneAchievement:
                    ProcessMilestoneRep(action);
                    break;

                case GameActionType.ContractComplete:
                // A contract parameter's own reputation goes through the same curve.
                case GameActionType.ContractParameterComplete:
                    ProcessContractCompleteRep(action);
                    break;

                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    ProcessContractPenaltyRep(action);
                    break;

                case GameActionType.ReputationInitial:
                    ProcessReputationInitial(action);
                    break;

                case GameActionType.StrategyActivate:
                    ProcessStrategySetupReputation(action);
                    break;

                case GameActionType.StockPoolAdjustment:
                    ProcessStockPoolAdjustment(action);
                    break;

                default:
                    // Not a rep-affecting action — skip silently
                    return;
            }
        }

        // ================================================================
        // Per-type processing
        // ================================================================

        private void ProcessRepEarning(GameAction action)
        {
            // A live-only cheat gain (owner ruling 2026-12-07) holds what stock applied: post-curve
            // off the pool's own change (a debug console set runs no curve at all), so it is
            // applied as stored, never curved again.
            if (action.RepSource == ReputationSource.LiveOnly)
            {
                // A mod's gain another timeline already earned is not credited again
                // (LiveOnlyIncome.DecideAbsorb; 0 on a cheat).
                float applied = action.NominalRep - action.LiveOnlyAbsorbed;
                action.EffectiveRep = applied;
                runningRep += applied;
                ParsekLog.Verbose(Tag,
                    $"RepEarning (LiveOnly, as applied) at UT={action.UT.ToString("F1", IC)}: " +
                    $"effective={applied.ToString("F2", IC)}, runningRep={runningRep.ToString("F2", IC)}" +
                    $" (reason={action.IncomeReason ?? "null"})");
                return;
            }

            // A strategy conversion leg earns its cause's share (design 3.15 step 7; 1 elsewhere).
            // Mission and mod income another timeline already earned is not credited again
            // (LiveOnlyIncome.DecideAbsorb, nominal units; 0 on every other row).
            float nominal = (action.NominalRep - action.LiveOnlyAbsorbed) * action.ConversionShare;
            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta;
            runningRep = result.newRep;

            ParsekLog.Verbose(Tag,
                $"RepEarning at UT={action.UT.ToString("F1", IC)}: nominal={nominal.ToString("F2", IC)}, " +
                $"effective={result.actualDelta.ToString("F2", IC)}, runningRep={runningRep.ToString("F2", IC)}" +
                $" (recording={action.RecordingId ?? "null"})");
        }

        private void ProcessRepPenalty(GameAction action)
        {
            // Strategy currency-exchange losses (Bail-Out Grant CurrencyExchanger input,
            // TransactionReasons.StrategyInput) are captured straight from the
            // ReputationChanged event, so NominalPenalty already holds the ACTUAL
            // post-curve magnitude KSP applied. Re-running ApplyReputationCurve here would
            // double-apply the curve, so this source is treated as already-effective and
            // bypasses the curve. See docs/dev/plans/fix-bailout-grant-currency-exchange-capture.md.
            //
            // KerbalDeath is the SECOND pre-curved source, for the same reason and no
            // other: LedgerOrchestrator.CreateKerbalDeathRepPenaltyActions reads its
            // magnitude off the captured ReputationChanged(VesselLoss) event, i.e. the
            // amount KSP measured off its own pool AFTER curving it (both CL-1
            // pod-impact flights: "Added -9.999828 (-10) reputation: 'VesselLoss'").
            // Re-curving it here would apply the curve twice.
            //
            // ContractDecline is the THIRD, same reason again:
            // GameStateEventConverter.ConvertContractDeclineReputation reads its magnitude
            // off the ReputationChanged(ContractDecline) event stock fires after
            // AddReputation(-Career.RepLossDeclined) has curved it. All three pre-curved
            // sources are captures of what stock already applied; every other source
            // carries a NOMINAL amount and must be curved.
            //
            // LiveOnly is the FOURTH: a cheat's reputation loss read off the
            // ReputationChanged(Cheating) event (owner ruling 2026-12-07), what stock applied.
            //
            // ReputationPenaltySource.StrategyConverter DELIBERATELY DOES NOT MATCH HERE.
            // That source is the QUERY family's debit leg and carries the query's
            // PRE-curve effect delta - the argument stock's
            // Reputation.OnCurrenciesModified hands to addReputation_granular - so it
            // must fall through to the ordinary curve arm below and be re-derived at the
            // reconstruction's own running rep. This stays an OR of explicit
            // equalities, never a source SET: a set is how the debit leg gets silently
            // swept in.
            if (action.RepPenaltySource == ReputationPenaltySource.Strategy
                || action.RepPenaltySource == ReputationPenaltySource.KerbalDeath
                || action.RepPenaltySource == ReputationPenaltySource.ContractDecline
                || action.RepPenaltySource == ReputationPenaltySource.LiveOnly)
            {
                // Already effective (negative), less what another timeline already lost (a mod's
                // loss only, LiveOnlyIncome.DecideAbsorb).
                float effective = -(action.NominalPenalty - action.LiveOnlyAbsorbed);
                action.EffectiveRep = effective;
                runningRep += effective;

                ParsekLog.Verbose(Tag,
                    $"RepPenalty ({action.RepPenaltySource}, pre-curved) at UT={action.UT.ToString("F1", IC)}: " +
                    $"nominalPenalty={action.NominalPenalty.ToString("F2", IC)}, " +
                    $"effective={effective.ToString("F2", IC)}, runningRep={runningRep.ToString("F2", IC)}" +
                    $" (recording={action.RecordingId ?? "null"})");
                return;
            }

            // NominalPenalty is stored as a positive magnitude; curve expects negative input for losses.
            // A converter leg is charged its cause's share (design 3.15 step 7; 1 elsewhere).
            float nominal = -action.NominalPenalty * action.ConversionShare;
            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta; // negative
            runningRep = result.newRep;

            ParsekLog.Verbose(Tag,
                $"RepPenalty at UT={action.UT.ToString("F1", IC)}: nominalPenalty={action.NominalPenalty.ToString("F2", IC)}, " +
                $"effective={result.actualDelta.ToString("F2", IC)}, runningRep={runningRep.ToString("F2", IC)}" +
                $" (recording={action.RecordingId ?? "null"})");
        }

        private void ProcessMilestoneRep(GameAction action)
        {
            if (!action.Effective)
            {
                action.EffectiveRep = 0f;
                ParsekLog.Verbose(Tag,
                    $"Milestone rep skipped (not effective) at UT={action.UT.ToString("F1", IC)}" +
                    $": milestoneId={action.MilestoneId ?? "null"}");
                return;
            }

            // A partly credited world-record row earns only its new thresholds (3.15 step 4).
            float nominal = action.CreditedMilestoneRep;
            if (nominal == 0f)
                return;

            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta;
            runningRep = result.newRep;

            // Bug #593: every effective milestone re-emits this line on every
            // recalc walk, even though milestoneId/recordingId/nominal/UT
            // don't change between walks for the SAME action. Rate-limit per
            // stable GameAction.ActionId so distinct grants (same
            // milestoneId+recordingId but different UT or reward) still each
            // log once on their first walk.
            string actionIdKey = !string.IsNullOrEmpty(action.ActionId)
                ? action.ActionId
                : string.Format(IC, "{0}|{1}|{2}|{3}",
                    action.MilestoneId ?? "null",
                    action.RecordingId ?? "(none)",
                    action.UT.ToString("R", IC),
                    nominal.ToString("R", IC));
            string key = "milestone-rep-action-" + actionIdKey;
            ParsekLog.VerboseRateLimited(Tag, key,
                $"Milestone rep at UT={action.UT.ToString("F1", IC)}: " +
                $"actionId={action.ActionId ?? "(none)"}, " +
                $"milestoneId={action.MilestoneId ?? "null"}, " +
                $"recordingId={action.RecordingId ?? "(none)"}, " +
                $"nominal={nominal.ToString("F2", IC)}, effective={result.actualDelta.ToString("F2", IC)}, " +
                $"runningRep={runningRep.ToString("F2", IC)}");
        }

        private void ProcessContractCompleteRep(GameAction action)
        {
            if (!action.Effective)
            {
                action.EffectiveRep = 0f;
                ParsekLog.Verbose(Tag,
                    $"Contract complete rep skipped (not effective) at UT={action.UT.ToString("F1", IC)}" +
                    $": contractId={action.ContractId ?? "null"}{FundsModule.FormatParameterSuffix(action)}");
                return;
            }

            float nominal = action.TransformedRepReward;
            if (nominal == 0f)
                return;

            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta;
            runningRep = result.newRep;

            ParsekLog.Verbose(Tag,
                $"Contract complete rep at UT={action.UT.ToString("F1", IC)}: contractId={action.ContractId ?? "null"}" +
                $"{FundsModule.FormatParameterSuffix(action)}, " +
                $"nominal={nominal.ToString("F2", IC)}, effective={result.actualDelta.ToString("F2", IC)}, " +
                $"runningRep={runningRep.ToString("F2", IC)}");
        }

        private void ProcessContractPenaltyRep(GameAction action)
        {
            float nominal = -action.RepPenalty;
            if (nominal == 0f)
                return;

            // ContractsModule marks a fail / cancel of an already-resolved contract
            // ineffective: stock takes the penalty once, on the transition.
            if (!action.Effective)
            {
                action.EffectiveRep = 0f;
                ParsekLog.Verbose(Tag,
                    $"Contract {action.Type} rep skipped (not effective: contract already resolved) " +
                    $"at UT={action.UT.ToString("F1", IC)}: contractId={action.ContractId ?? "null"}");
                return;
            }

            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta; // negative
            runningRep = result.newRep;

            ParsekLog.Verbose(Tag,
                $"Contract {action.Type} rep at UT={action.UT.ToString("F1", IC)}: " +
                $"contractId={action.ContractId ?? "null"}, " +
                $"nominalPenalty={action.RepPenalty.ToString("F2", IC)}, effective={result.actualDelta.ToString("F2", IC)}, " +
                $"runningRep={runningRep.ToString("F2", IC)}");
        }

        private void ProcessStrategySetupReputation(GameAction action)
        {
            float nominal = -action.SetupReputationCost;
            if (nominal == 0f)
                return;
            if (!action.Effective)
            {
                // Owner ruling 9: repeats an activation an uninstall gap takeover kept
                // (StrategiesModule.MarkTakeoverRepeats); EffectiveRep stays 0.
                ParsekLog.Verbose(Tag,
                    $"StrategyActivate rep not charged at UT={action.UT.ToString("F1", IC)}: " +
                    $"strategyId={action.StrategyId ?? "null"} ({action.NotCountedReason}), " +
                    $"runningRep={runningRep.ToString("F2", IC)}");
                return;
            }

            var result = ApplyReputationCurve(nominal, runningRep);

            action.EffectiveRep = result.actualDelta;
            runningRep = result.newRep;

            ParsekLog.Verbose(Tag,
                $"StrategyActivate rep at UT={action.UT.ToString("F1", IC)}: " +
                $"strategyId={action.StrategyId ?? "null"}, " +
                $"nominalPenalty={action.SetupReputationCost.ToString("F2", IC)}, " +
                $"effective={result.actualDelta.ToString("F2", IC)}, " +
                $"runningRep={runningRep.ToString("F2", IC)}");
        }

        // ================================================================
        // Reputation initial seed
        // ================================================================

        /// <summary>
        /// Processes a ReputationInitial action: sets baseline reputation for mid-career install.
        /// Directly sets the running reputation without applying the curve — the initial value
        /// is the actual reputation the player has, not a nominal delta.
        /// </summary>
        internal void ProcessReputationInitial(GameAction action)
        {
            // Stock reputation is a float; a seed read off it is exact as a double.
            float initial = (float)action.InitialReputation;
            runningRep += initial;
            hasInitialSeed = true;

            ParsekLog.Info(Tag,
                $"ReputationInitial: seed={initial.ToString("R", IC)}, " +
                $"runningRep={runningRep.ToString("R", IC)}");
        }

        // ================================================================
        // Stock pool reference (committed-value rule plan section 2.4)
        // ================================================================

        /// <summary>
        /// True for every action type this module moves the reputation pool for (the stock pool
        /// reference tracks these rows, at their walk effect). A
        /// <see cref="GameActionType.StockPoolAdjustment"/> is tracked per pool by the reference
        /// itself and is not listed here.
        /// </summary>
        internal static bool AffectsReputation(GameActionType type)
        {
            switch (type)
            {
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty:
                case GameActionType.MilestoneAchievement:
                case GameActionType.ContractComplete:
                case GameActionType.ContractParameterComplete:
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                case GameActionType.StrategyActivate:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Processes a reputation <see cref="GameActionType.StockPoolAdjustment"/>: the amount
        /// stock already applied to the pool, stored post-curve and applied as stored (as a
        /// <see cref="ReputationPenaltySource.KerbalDeath"/> penalty is).
        /// </summary>
        private void ProcessStockPoolAdjustment(GameAction action)
        {
            if (action.AdjustmentPool != StockPool.Reputation)
                return;
            float amount = (float)action.AdjustmentAmount;
            action.EffectiveRep = amount;
            runningRep += amount;
            ParsekLog.Verbose(Tag,
                $"StockPoolAdjustment: {amount.ToString("R", IC)} (post-curve) id={action.ActionId ?? "(none)"} " +
                $"ut={action.UT.ToString("R", IC)} runningRep={runningRep.ToString("R", IC)}");
        }

        // ================================================================
        // Public query
        // ================================================================

        /// <summary>
        /// True when the module processed a ReputationInitial action during the walk.
        /// When false, the module has no seed balance and KSP reputation should not be patched.
        /// </summary>
        internal bool HasSeed => hasInitialSeed;

        /// <summary>
        /// Returns the current running reputation after the most recent recalculation walk.
        /// </summary>
        internal float GetRunningRep()
        {
            return runningRep;
        }

        // ================================================================
        // Curve implementation (Spike A findings)
        // ================================================================

        /// <summary>
        /// Replicates KSP's addReputation_granular algorithm.
        /// Splits the nominal delta into integer-sized steps, applies the curve
        /// multiplier at each step based on current rep.
        ///
        /// For positive nominal: uses addition curve (gain diminishes at high rep).
        /// For negative nominal: uses subtraction curve (loss amplified at high rep).
        ///
        /// THE FINAL (RESIDUAL) STEP IS FED FROM THE ACCUMULATED ACTUAL, NOT FROM THE
        /// NOMINAL STEP COUNT. Decompiled `Reputation.addReputation_granular` keeps a
        /// running post-curve total (`num2`) and sizes its last step as
        /// `ModifyReputationDelta(value - num2)` - i.e. the residual is whatever the
        /// curve-attenuated unit steps FAILED to deliver, which is why stock's own pool
        /// lands on (essentially) the nominal value for small awards. Computing the
        /// residual as `nominal - (delta * num)` instead makes it identically ZERO for
        /// every integer nominal, so the top-up is skipped and the award lands short by
        /// the curve loss (~0.075% per unit near rep 0, growing with |rep|). That was
        /// CAREER-MILESTONE-REP-AWARD-RECONSTRUCTS-LOW: two +1 milestone awards
        /// reconstructed to 1.9985168 against KSP's own 1.99999881.
        ///
        /// For |nominal| &lt; 1 the loop is the residual step alone and `accumulated` is
        /// still 0 there, so sub-unit awards are bit-identical either way.
        /// </summary>
        internal static (float actualDelta, float newRep) ApplyReputationCurve(
            float nominal, float currentRep, float repRange = RepRange)
        {
            if (nominal == 0f)
                return (0f, currentRep);

            int num = (int)Math.Abs(nominal);
            float delta = Math.Sign(nominal);
            float accumulated = 0f;
            float rep = currentRep;

            for (int i = 0; i <= num; i++)
            {
                float input = (i != num) ? delta : (nominal - accumulated);
                if (input == 0f)
                    continue;

                float time = rep / repRange;
                float mult = (input < 0f)
                    ? EvaluateSubtractionCurve(time)
                    : EvaluateAdditionCurve(time);
                float step = input * mult;
                rep += step;
                accumulated += step;
            }

            return (accumulated, rep);
        }

        // ================================================================
        // Hermite spline curve evaluators
        // ================================================================

        // reputationAddition keyframes (5 keys) from Spike A
        private static readonly float[] addTimes  = { -1.000108f, -0.505605f, 0.001540f, 0.501354f, 1.000023f };
        private static readonly float[] addValues = {  2.001723f,  1.500368f, 0.999268f, 0.503444f, -0.000005f };
        private static readonly float[] addInSlopes  = {  0.873274f, -2.772799f, 0.009784f, -2.572293f, -0.006748f };
        private static readonly float[] addOutSlopes = { -0.025381f, -2.772799f, 0.009784f, -2.572293f,  1.003260f };

        // reputationSubtraction keyframes (4 keys) from Spike A
        private static readonly float[] subTimes  = { -1.000136f, -1.000038f, -0.000005f, 1.000356f };
        private static readonly float[] subValues = { -0.000129f,  0.049983f,  1.000065f, 1.998481f };
        private static readonly float[] subInSlopes  = { -1216.706f, 2.479460f, 0.950051f, 0.998054f };
        private static readonly float[] subOutSlopes = {   510.160f, 0.950051f, 0.998054f, 0.949444f };

        /// <summary>
        /// Evaluates the reputation addition (gain) curve at the given normalized time.
        /// Time is currentRep / repRange, typically in [-1, +1].
        /// Returns the multiplier to apply to a positive reputation delta.
        /// </summary>
        internal static float EvaluateAdditionCurve(float time)
        {
            return EvaluateHermiteSpline(time,
                addTimes, addValues, addInSlopes, addOutSlopes);
        }

        /// <summary>
        /// Evaluates the reputation subtraction (loss) curve at the given normalized time.
        /// Time is currentRep / repRange, typically in [-1, +1].
        /// Returns the multiplier to apply to a negative reputation delta.
        /// </summary>
        internal static float EvaluateSubtractionCurve(float time)
        {
            return EvaluateHermiteSpline(time,
                subTimes, subValues, subInSlopes, subOutSlopes);
        }

        /// <summary>
        /// Evaluates a cubic Hermite spline defined by keyframes.
        /// Clamps to boundary values outside the key range.
        /// Uses outSlope of left key and inSlope of right key for each segment,
        /// matching Unity's AnimationCurve behavior.
        /// </summary>
        private static float EvaluateHermiteSpline(
            float time, float[] times, float[] values,
            float[] inSlopes, float[] outSlopes)
        {
            int count = times.Length;
            if (count == 0)
                return 0f;

            // Clamp to first/last key
            if (time <= times[0])
                return values[0];
            if (time >= times[count - 1])
                return values[count - 1];

            // Find the segment
            int left = 0;
            for (int i = 0; i < count - 1; i++)
            {
                if (time < times[i + 1])
                {
                    left = i;
                    break;
                }
            }

            int right = left + 1;
            float dt = times[right] - times[left];
            if (dt <= 0f)
                return values[left];

            float t = (time - times[left]) / dt;

            // Unity AnimationCurve uses outSlope of left key, inSlope of right key
            // Tangents are scaled by the segment duration
            float m0 = outSlopes[left] * dt;
            float m1 = inSlopes[right] * dt;

            return CubicHermite(t, values[left], m0, values[right], m1);
        }

        /// <summary>
        /// Standard cubic Hermite interpolation.
        /// t in [0,1], p0/p1 are endpoint values, m0/m1 are endpoint tangents.
        /// </summary>
        internal static float CubicHermite(float t, float p0, float m0, float p1, float m1)
        {
            float t2 = t * t;
            float t3 = t2 * t;

            float h00 = 2f * t3 - 3f * t2 + 1f;
            float h10 = t3 - 2f * t2 + t;
            float h01 = -2f * t3 + 3f * t2;
            float h11 = t3 - t2;

            return h00 * p0 + h10 * m0 + h01 * p1 + h11 * m1;
        }

        /// <summary>One summary per walk of the floor and the debt (only when a plan is installed).</summary>
        public void PostWalk()
        {
            if (floorState.Plan == null)
                return;
            string summary = floorState.Summary();
            ParsekLog.VerboseOnChange(Tag, "floor-walk|reputation", summary,
                $"Floor walk: pool=Reputation {summary} runningRep={runningRep.ToString("R", IC)}");
        }
    }
}
