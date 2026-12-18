using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Strategy module — tracks active strategies and transforms contract rewards.
    /// Strategies divert a percentage of one contract reward resource into another.
    ///
    /// Registered as the Strategy tier in <see cref="RecalculationEngine"/> — dispatched
    /// between first-tier modules (Science, Milestones, Contracts, Kerbals) and
    /// second-tier modules (Funds, Reputation).
    ///
    /// The active set is the walk's state at its cutoff: a strategy is active from its
    /// StrategyActivate row until a matching StrategyDeactivate row, and a walk cut off at
    /// the current UT leaves exactly the strategies active now. Nothing here reserves a
    /// slot from UT=0; the committed-timeline slot check lives at the stock control
    /// (<c>StrategyReservationPredicates</c>), and <c>KspStatePatcher.PatchStrategies</c>
    /// writes this set into stock <c>StrategySystem</c>.
    ///
    /// Pure computation — no KSP state access.
    /// Design doc: section 11 (Strategies Module).
    /// </summary>
    internal class StrategiesModule : IResourceModule, IProjectionCloneableModule
    {
        private const string Tag = "Strategies";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Active strategies on the timeline. Key = strategyId, Value = activation state.
        /// A strategy is "active" from its StrategyActivate action until a matching
        /// StrategyDeactivate action.
        /// </summary>
        private readonly Dictionary<string, StrategyState> activeStrategies
            = new Dictionary<string, StrategyState>();

        /// <summary>
        /// Every strategy id the walk saw a StrategyActivate row for, active or not. The
        /// state patch only deactivates a stock strategy the ledger manages: one activated
        /// before Parsek had a ledger has no row here and is left alone.
        /// </summary>
        private readonly HashSet<string> everActivated = new HashSet<string>();

        /// <summary>
        /// Administration building slot limit. Determined by building level:
        /// 1 at level 1, 2 at level 2, 3 at level 3. Default 1.
        /// </summary>
        private int maxSlots = 1;

        // ================================================================
        // Internal state type
        // ================================================================

        internal class StrategyState
        {
            public string StrategyId;
            public StrategyResource SourceResource;
            public StrategyResource TargetResource;
            public float Commitment;
            public double ActivateUT;
        }

        // ================================================================
        // IResourceModule
        // ================================================================

        /// <inheritdoc/>
        public void Reset()
        {
            int previousCount = activeStrategies.Count;
            activeStrategies.Clear();
            everActivated.Clear();
            ParsekLog.Verbose(Tag, $"Reset: cleared {previousCount} active strategies");
        }

        /// <inheritdoc/>
        public bool PrePass(List<GameAction> actions, double? walkNowUT = null)
        {
            // No pre-pass needed for strategies; walkNowUT is ignored.
            return false;
        }

        /// <summary>
        /// Processes a single game action. Handles StrategyActivate and StrategyDeactivate.
        /// For ContractComplete actions with Effective=true, applies the strategy transform
        /// to divert source resource rewards into the target resource.
        /// All other action types are ignored.
        /// </summary>
        public void ProcessAction(GameAction action)
        {
            switch (action.Type)
            {
                case GameActionType.StrategyActivate:
                    ProcessActivate(action);
                    break;
                case GameActionType.StrategyDeactivate:
                    ProcessDeactivate(action);
                    break;
                case GameActionType.ContractComplete:
                    TransformContractReward(action);
                    break;
            }
        }

        // ================================================================
        // Strategy lifecycle
        // ================================================================

        private void ProcessActivate(GameAction action)
        {
            string id = action.StrategyId ?? "";

            if (activeStrategies.ContainsKey(id))
            {
                ParsekLog.Warn(Tag,
                    $"Activate: strategyId='{id}' already active, overwriting previous activation");
            }

            var state = new StrategyState
            {
                StrategyId = id,
                SourceResource = action.SourceResource,
                TargetResource = action.TargetResource,
                Commitment = action.Commitment,
                ActivateUT = action.UT
            };

            activeStrategies[id] = state;
            everActivated.Add(id);

            // Runs once per recalculation walk (every load, commit and clock crossing), so it
            // is a walk diagnostic; the activation event itself is logged once at capture by
            // GameStateRecorder and LedgerOrchestrator.
            ParsekLog.Verbose(Tag,
                $"Activate: strategyId='{id}' source={action.SourceResource} " +
                $"target={action.TargetResource} commitment={action.Commitment.ToString("F2", IC)} " +
                $"setupCost={action.SetupCost.ToString("F1", IC)} " +
                $"ut={action.UT.ToString("F1", IC)} activeCount={activeStrategies.Count}/{maxSlots}");
        }

        /// <summary>
        /// Pure: a deactivation for a strategy no activation of this walk named is unmanaged
        /// (the strategy was active before Parsek was installed, so the ledger has no activate
        /// row for it): expected, not an inconsistency. A deactivation of a strategy the walk
        /// activated and already ended is a real inconsistency.
        /// </summary>
        internal static bool IsUnmanagedDeactivate(string strategyId, ICollection<string> activatedThisWalk)
        {
            return activatedThisWalk == null || !activatedThisWalk.Contains(strategyId ?? "");
        }

        private void ProcessDeactivate(GameAction action)
        {
            string id = action.StrategyId ?? "";

            if (!activeStrategies.ContainsKey(id))
            {
                if (IsUnmanagedDeactivate(id, everActivated))
                {
                    // A strategy active before Parsek was installed: the ledger never
                    // activated it, so its stock-captured end is expected and harmless. Runs
                    // on every walk, so rate-limited per strategy.
                    ParsekLog.VerboseRateLimited(Tag, "deactivate-unmanaged:" + id,
                        $"Deactivate: strategyId='{id}' was never activated by the ledger " +
                        "(active before Parsek was installed, unmanaged), ignoring");
                    return;
                }
                ParsekLog.Warn(Tag,
                    $"Deactivate: strategyId='{id}' not currently active, ignoring");
                return;
            }

            activeStrategies.Remove(id);

            // Per-walk diagnostic, like the Activate line above.
            ParsekLog.Verbose(Tag,
                $"Deactivate: strategyId='{id}' ut={action.UT.ToString("F1", IC)} " +
                $"activeCount={activeStrategies.Count}/{maxSlots}");
        }

        // ================================================================
        // Contract reward transform
        // ================================================================

        /// <summary>
        /// #439 Phase A: documented identity no-op.
        ///
        /// Stock KSP strategies (Strategies.Effects.CurrencyConverter /
        /// CurrencyOperation) subscribe <c>GameEvents.Modifiers.OnCurrencyModifierQuery</c>
        /// and mutate the pending currency query BEFORE KSP's Funding /
        /// ReputationHandler / ResearchAndDevelopment code fires the final
        /// <c>FundsChanged</c> / <c>ReputationChanged</c> / <c>ScienceChanged</c>
        /// event. Our <see cref="GameStateRecorder.OnContractCompleted"/> captures
        /// <c>contract.FundsCompletion</c> / <c>RepCompletion</c> / <c>ScienceCompletion</c>
        /// which ARE the post-transform values — applying Commitment a second time here
        /// would double-divert.
        ///
        /// The method is retained (not deleted) so the action walk still dispatches
        /// ContractComplete through StrategiesModule for future extension (e.g. for
        /// mod strategies that bypass the modifier-query path, or for a UI overlay that
        /// needs to display "X% diverted" attribution). Phase A emits one VERBOSE line
        /// per call so the no-op is observable in logs.
        ///
        /// See <c>docs/dev/done/plans/fix-439-strategy-lifecycle-capture.md</c> section 3.5
        /// (option B) for the full rationale and option C deferral.
        /// </summary>
        internal void TransformContractReward(GameAction action)
        {
            if (action.Type != GameActionType.ContractComplete)
                return;

            ParsekLog.Verbose(Tag,
                $"StrategiesModule.TransformContractReward: identity no-op (KSP " +
                $"CurrencyModifierQuery already transformed contract reward pre-event) " +
                $"contractId='{action.ContractId ?? "(none)"}' " +
                $"activeStrategies={activeStrategies.Count}");
        }

        // ================================================================
        // Query methods
        // ================================================================

        /// <summary>
        /// Returns the number of strategies active at the walk's cutoff: activated and not
        /// yet deactivated.
        /// </summary>
        internal int GetActiveStrategyCount()
        {
            return activeStrategies.Count;
        }

        /// <summary>
        /// Returns the number of available Administration building slots.
        /// </summary>
        internal int GetAvailableSlots()
        {
            return maxSlots - activeStrategies.Count;
        }

        /// <summary>
        /// The ids of the strategies active at the walk's cutoff, sorted ordinally.
        /// </summary>
        internal List<string> GetActiveStrategyIds()
        {
            var ids = new List<string>(activeStrategies.Keys);
            ids.Sort(System.StringComparer.Ordinal);
            return ids;
        }

        /// <summary>
        /// Every id the walk saw a StrategyActivate row for, whether or not it is still active,
        /// sorted ordinally.
        /// </summary>
        internal List<string> GetManagedStrategyIds()
        {
            var ids = new List<string>(everActivated);
            ids.Sort(System.StringComparer.Ordinal);
            return ids;
        }

        /// <summary>
        /// Returns whether the given strategy is currently active on the timeline.
        /// </summary>
        internal bool IsStrategyActive(string strategyId)
        {
            return activeStrategies.ContainsKey(strategyId);
        }

        /// <summary>
        /// Returns the state stored for an active strategy, so a caller can see WHICH
        /// activation is held and not merely how many there are: a re-activation of the same
        /// id overwrites the stored commitment and resources, and nothing else on this
        /// surface can tell an overwrite from an ignore. Read-only - the returned instance is
        /// the stored one and must not be mutated.
        /// </summary>
        internal bool TryGetActiveStrategy(string strategyId, out StrategyState state)
        {
            return activeStrategies.TryGetValue(strategyId ?? "", out state);
        }

        /// <summary>
        /// Sets the maximum number of strategy slots. For testing and facility level updates.
        /// </summary>
        internal void SetMaxSlots(int slots)
        {
            maxSlots = slots;
            ParsekLog.Verbose(Tag, $"SetMaxSlots: maxSlots={maxSlots}");
        }

        public IResourceModule CreateProjectionClone()
        {
            var clone = new StrategiesModule();
            clone.maxSlots = maxSlots;
            return clone;
        }

        public void PostWalk() { }
    }
}
