namespace Parsek
{
    internal static class KscActionExpectationClassifier
    {
        /// <summary>
        /// Classifies a <see cref="GameAction"/> type's reconciliation behavior on the
        /// KSC-write path: <see cref="KscReconcileClass.Untransformed"/> types have raw action fields that
        /// equal the post-walk contribution (WARN on missing/mismatched event);
        /// <see cref="KscReconcileClass.Transformed"/> types are subject to strategy diversion or reputation
        /// curve (skip with VERBOSE until a post-walk reconciliation phase lands);
        /// <see cref="KscReconcileClass.NoResourceImpact"/> types short-circuit silently.
        /// </summary>
        internal enum KscReconcileClass
        {
            NoResourceImpact,
            Untransformed,
            Transformed
        }

        /// <summary>
        /// Compact description of what an untransformed action expects to see in
        /// GameStateStore: up to three resource legs, each with its event type, the
        /// KSP <c>TransactionReasons</c> key the emitter writes on it, and the signed
        /// delta the action's raw field should represent. Returned by
        /// <see cref="ClassifyAction"/>.
        /// </summary>
        internal enum KscExpectationLegMode
        {
            Direct = 0,
            ReputationCurve = 1
        }

        internal struct KscExpectationLeg
        {
            public bool IsPresent;
            public GameStateEventType EventType;
            public string ExpectedReasonKey;
            public double ExpectedDelta;
            public KscExpectationLegMode Mode;
        }

        internal struct KscActionExpectation
        {
            public KscReconcileClass Class;
            public KscExpectationLeg FundsLeg;
            public KscExpectationLeg ScienceLeg;
            public KscExpectationLeg ReputationLeg;
            public string SkipReason;            // meaningful only when Class == Transformed

            public int LegCount
            {
                get
                {
                    int count = 0;
                    if (FundsLeg.IsPresent) count++;
                    if (ScienceLeg.IsPresent) count++;
                    if (ReputationLeg.IsPresent) count++;
                    return count;
                }
            }
        }

        internal static KscActionExpectation ClassifyAction(GameAction action)
        {
            if (action == null)
                return new KscActionExpectation { Class = KscReconcileClass.NoResourceImpact };

            // A live-only row (design 3.15 step 9, a cheat's gain or loss) is filed from the very
            // change it records, under a reason no purchase or research event carries: it pairs
            // with nothing, and as a part purchase or tech leg it would be summed into the
            // reconcile of a real purchase at the same moment.
            if (action.IsLiveOnlyIncome)
            {
                return new KscActionExpectation
                {
                    Class = KscReconcileClass.Transformed,
                    SkipReason = "live-only income or loss -- filed from its own pool change, no paired event"
                };
            }

            switch (action.Type)
            {
                // ---- Untransformed: raw field equals post-walk contribution. ----

                case GameActionType.FundsSpending:
                    // The KSC path uses FundsSpending for part purchases (via
                    // ConvertPartPurchased → source=Other) and for rollout deductions
                    // (#445, OnVesselRolloutSpending → source=VesselBuild). Each pairs
                    // with a different KSP TransactionReasons key on FundsChanged.
                    // Strategy input (source=Strategy) is not yet captured on KSC (Phase
                    // E1.5) — skip if we ever see it. Stock bypass=true part unlocks
                    // now record a zero charged cost in GameStateRecorder, so they stay
                    // on the untransformed path here and short-circuit later via the
                    // zero-expected-delta early return in ReconcileKscAction.
                    if (action.FundsSpendingSource == FundsSpendingSource.Strategy)
                    {
                        return new KscActionExpectation
                        {
                            Class = KscReconcileClass.Transformed,
                            SkipReason = "strategy spending not yet KSC-captured (Phase E1.5)"
                        };
                    }
                    if (action.FundsSpendingSource == FundsSpendingSource.StrategyConverter)
                    {
                        // The QUERY family's funds debit (Appreciation Campaign,
                        // Outsourced R&D, Leadership Initiative's contract multiplier).
                        // The converter mutates a CurrencyModifierQuery IN PLACE and the
                        // FundsChanged that follows carries the ORIGINAL transaction
                        // reason and the NET amount - so there is no reason-keyed event to
                        // pair against, and the default RnDPartPurchase expectation below
                        // would WARN on every row. Same standing as the query-family
                        // science credit and reputation legs, stated here rather than
                        // inherited from the Strategy arm above: that one HAS a
                        // StrategyInput event and skips for a different reason.
                        return new KscActionExpectation
                        {
                            Class = KscReconcileClass.Transformed,
                            SkipReason = "strategy currency-converter funds debit -- no " +
                                         "reason-keyed event exists for the query family"
                        };
                    }
                    if (action.FundsSpendingSource == FundsSpendingSource.VesselBuild)
                    {
                        return new KscActionExpectation
                        {
                            Class = KscReconcileClass.Untransformed,
                            FundsLeg = CreateExpectationLeg(
                                GameStateEventType.FundsChanged,
                                "VesselRollout",
                                -action.FundsSpent)
                        };
                    }
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "RnDPartPurchase",
                            -action.FundsSpent)
                    };

                case GameActionType.ScienceSpending:
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        ScienceLeg = CreateExpectationLeg(
                            GameStateEventType.ScienceChanged,
                            LedgerOrchestrator.TechResearchScienceReasonKey,
                            -action.Cost)
                    };

                case GameActionType.FacilityUpgrade:
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "StructureConstruction",
                            -action.FacilityCost)
                    };

                case GameActionType.FacilityRepair:
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "StructureRepair",
                            -action.FacilityCost)
                    };

                case GameActionType.KerbalHire:
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "CrewRecruited",
                            -action.HireCost)
                    };

                case GameActionType.ContractAccept:
                    // Advance funds are unconditional (FundsModule.ProcessContractAccept
                    // does not strategy-transform the advance). Zero-advance contracts
                    // produce no FundsChanged event and are silent.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed,
                        FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "ContractAdvance",
                            action.HasAcceptFee ? -action.AcceptFeeCharged : action.AdvanceFunds)
                    };

                case GameActionType.StrategyActivate:
                    // Strategy.Activate() charges all three setup-cost resources with the
                    // same TransactionReasons.StrategySetup key. Funds and science are
                    // direct deltas. Reputation goes through KSP's granular curve, so the
                    // reconciliation leg marks that and ReconcileKscAction derives the
                    // expected actual delta from the observed starting rep.
                    var strategyExpectation = new KscActionExpectation
                    {
                        Class = KscReconcileClass.Untransformed
                    };
                    if (action.SetupCost != 0f)
                    {
                        strategyExpectation.FundsLeg = CreateExpectationLeg(
                            GameStateEventType.FundsChanged,
                            "StrategySetup",
                            -action.SetupCost);
                    }
                    if (action.SetupScienceCost != 0f)
                    {
                        strategyExpectation.ScienceLeg = CreateExpectationLeg(
                            GameStateEventType.ScienceChanged,
                            "StrategySetup",
                            -action.SetupScienceCost);
                    }
                    if (action.SetupReputationCost != 0f)
                    {
                        strategyExpectation.ReputationLeg = CreateExpectationLeg(
                            GameStateEventType.ReputationChanged,
                            "StrategySetup",
                            -action.SetupReputationCost,
                            KscExpectationLegMode.ReputationCurve);
                    }
                    return strategyExpectation;

                // ---- Transformed: raw fields do not equal post-walk contribution. ----

                case GameActionType.ContractComplete:
                // A parameter's own reward: same fields, same curve, same post-walk pairing.
                case GameActionType.ContractParameterComplete:
                    // FundsReward/RepReward/ScienceReward subject to StrategiesModule's
                    // TransformedFundsReward/Rep/Science during the walk; RepReward also
                    // passes through ApplyReputationCurve. Per-action KSC path stays
                    // silent; post-walk hook reconciles (#440).
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "contract rewards -- post-walk hook reconciles (#440)"
                    };

                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    // FundsPenalty is raw, but RepPenalty passes through the reputation
                    // curve. Post-walk hook reconciles both legs (#440).
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "contract penalty -- post-walk hook reconciles (#440)"
                    };

                case GameActionType.MilestoneAchievement:
                    // Rep leg goes through the curve; funds/sci are identity today but
                    // post-walk hook reconciles all three legs (#440) for regression
                    // safety if a mod introduces a transform.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "milestone rewards -- post-walk hook reconciles (#440)"
                    };

                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty:
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "reputation curve -- post-walk hook reconciles (#440)"
                    };

                case GameActionType.FundsEarning:
                case GameActionType.ScienceEarning:
                    // Earning actions on the KSC path are direct deposits
                    // (recovery/contract/milestone flow through their own action types).
                    // FundsEarningSource.Strategy is one such direct KSC deposit today: the
                    // Bail-Out Grant CurrencyExchanger output, captured via OnKscSpending.
                    // Transformed/skip is correct for it (the post-walk reconciler also
                    // skips FundsEarningSource.Strategy), so no per-action KSC reconcile leg
                    // is needed. Post-walk hook reconciles the remaining safety path (#440).
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "direct earning -- post-walk hook reconciles (#440)"
                    };

                case GameActionType.StrategyScienceCredit:
                    // The query-family OUTPUT leg. There is no paired event AT ALL for
                    // this family (the converter mutates a CurrencyModifierQuery in
                    // place and the resulting ScienceChanged carries the ORIGINAL
                    // reason), so an Untransformed leg would WARN on every single row.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "strategy currency-converter science yield -- no " +
                                     "reason-keyed event exists for the query family"
                    };

                case GameActionType.StockPoolAdjustment:
                    // The drawdown guard's measured leak: by construction the part of the
                    // live pool no other row and no paired event explains, so there is no
                    // event to pair it against.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "stock pool adjustment -- the measured leak itself, no event to pair"
                    };

                case GameActionType.ScienceLabEarning:
                    // The science lab's subject-less credit, built FROM the very pool delta
                    // a reconcile leg would pair against (the lab's AddScience under
                    // ScienceTransmission / VesselRecovery), so the pair is self-consistent
                    // and an Untransformed leg could never catch anything.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "science lab credit -- captured from its own pool delta"
                    };

                case GameActionType.StrategyScienceDebit:
                    // The science INPUT leg of a strategy currency exchange, captured
                    // DIRECTLY from the very ScienceChanged(StrategyInput) event a
                    // reconcile leg would pair against - self-consistent, so an
                    // Untransformed leg could never catch anything, and two exchanges at
                    // one frozen KSC UT would sum to -2*cost against a -cost expectation
                    // and WARN falsely. Same reasoning (and the same precedent) as the
                    // FundsEarningSource.Strategy arm above. Listed EXPLICITLY rather
                    // than left to the default below: that default claims
                    // NoResourceImpact, which would be silently wrong forever for a row
                    // that moves the science pool.
                    return new KscActionExpectation
                    {
                        Class = KscReconcileClass.Transformed,
                        SkipReason = "strategy currency-exchange science leg -- captured " +
                                     "directly from ScienceChanged(StrategyInput), no " +
                                     "paired independent event"
                    };

                // ---- No resource impact: short-circuit silently. ----

                case GameActionType.KerbalAssignment:
                case GameActionType.KerbalRescue:
                case GameActionType.KerbalStandIn:
                case GameActionType.KerbalRecovered:
                // A dismissal moves no pool (stock's SackAvailable charges nothing).
                case GameActionType.KerbalDismissal:
                case GameActionType.VesselRecovered:
                case GameActionType.VesselTerminated:
                // A vessel's end outside a recording (race fact) moves no pool.
                case GameActionType.VesselEnded:
                case GameActionType.VesselDestroyed:
                case GameActionType.VesselDamaged:
                case GameActionType.ResourceScanUnlocked:
                // A milestone completion kind moves no pool.
                case GameActionType.MilestoneKindAchieved:
                // An unpaid world record reach moves no pool.
                case GameActionType.MilestoneRecordReached:
                // Another mod's progress moves no pool (what it pays has rows of its own).
                case GameActionType.ModProgress:
                case GameActionType.FacilityDestruction:
                case GameActionType.StrategyDeactivate:
                case GameActionType.FundsInitial:
                case GameActionType.ScienceInitial:
                case GameActionType.ReputationInitial:
                default:
                    return new KscActionExpectation { Class = KscReconcileClass.NoResourceImpact };
            }
        }

        private static KscExpectationLeg CreateExpectationLeg(
            GameStateEventType eventType,
            string expectedReasonKey,
            double expectedDelta,
            KscExpectationLegMode mode = KscExpectationLegMode.Direct)
        {
            return new KscExpectationLeg
            {
                IsPresent = true,
                EventType = eventType,
                ExpectedReasonKey = expectedReasonKey,
                ExpectedDelta = expectedDelta,
                Mode = mode
            };
        }
    }
}
