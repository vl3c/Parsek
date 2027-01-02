using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal enum ContractTerminalOutcome
    {
        Completed = 0,
        Failed = 1,
        DeadlineExpired = 2,
        Cancelled = 3,
        /// <summary>Stock ended the Active contract as OfferExpired (requirements no longer
        /// met); filed as a ContractCancel row with <see cref="GameAction.ContractRequirementsLost"/>.</summary>
        RequirementsLost = 4
    }

    /// <summary>
    /// First-tier resource module: tracks contract state machine transitions,
    /// slot reservation (all accepted contracts reserved from UT=0), and
    /// once-ever completion semantics.
    ///
    /// Pure computation — no KSP state access.
    ///
    /// Design doc: section 8 (Contracts Module).
    /// </summary>
    /// <summary>One contract parameter reward the walk credited, and its row's UT.</summary>
    internal struct CreditedContractParameter
    {
        internal string ContractId;
        internal string ParameterId;
        internal double UT;
    }

    /// <summary>One contract end the committed timeline reached (a counted completion, fail or
    /// cancel row), and its row's UT: what the live mirror closes an Active stock contract with
    /// while the KSP patch is deferred (<c>CommittedMilestoneReach</c>).</summary>
    internal struct CommittedContractOutcome
    {
        internal string ContractId;
        internal ContractTerminalOutcome Outcome;
        internal double UT;
    }

    internal class ContractsModule : IResourceModule, IProjectionCloneableModule
    {
        private const string Tag = "Contracts";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Active (accepted, unresolved) contracts. Key = contractId, Value = accept action.
        /// A contract is active from accept until resolution (complete/fail/cancel).
        /// All active contracts are reserved from UT=0 (slot consumed immediately).
        /// </summary>
        private readonly Dictionary<string, GameAction> activeContracts
            = new Dictionary<string, GameAction>();

        /// <summary>
        /// Contract IDs that have been effectively completed (once-ever).
        /// A second completion of the same contract sets Effective=false on the action.
        /// </summary>
        private readonly HashSet<string> creditedContracts = new HashSet<string>();

        /// <summary>
        /// Where in the walk each credited completion sits (its UT and capture sequence), keyed
        /// by contract id. Read by <see cref="ProcessParameterComplete"/>: a parameter row the
        /// walk reaches after its contract's completion is not counted (design 3.15 step 1,
        /// 8.3). Once ever, like <see cref="creditedContracts"/>.
        /// </summary>
        private readonly Dictionary<string, CompletionWalkPosition> creditedCompletionPositions
            = new Dictionary<string, CompletionWalkPosition>();

        private struct CompletionWalkPosition
        {
            internal double UT;
            internal long CaptureSequence;
        }

        /// <summary>
        /// (contractId, parameterId) pairs whose parameter reward the walk credited (key
        /// <see cref="ContractParameterCreditKey"/>). Stock pays a parameter once, so a second
        /// row for the same pair is not counted.
        /// </summary>
        private readonly HashSet<string> creditedParameters = new HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>The row that credited each parameter key (design 3.15 step 5's witness).</summary>
        private readonly Dictionary<string, IdentityWitness> parameterWitness =
            new Dictionary<string, IdentityWitness>(System.StringComparer.Ordinal);

        /// <summary>Per contract, the row that ended its latest lifecycle (a credited completion,
        /// a deadline expiry or an explicit fail / cancel): the witness a later outcome or
        /// reward of the same contract repeats (design 3.15 step 5).</summary>
        private readonly Dictionary<string, IdentityWitness> outcomeWitness =
            new Dictionary<string, IdentityWitness>(System.StringComparer.Ordinal);

        /// <summary>
        /// The credited parameter rows in walk order, with their UT: what
        /// <c>KspStatePatcher</c> marks Complete on stock's live parameter once the clock has
        /// passed them, so stock cannot pay a reward the ledger already holds a second time.
        /// </summary>
        private readonly List<CreditedContractParameter> creditedParameterRows = new List<CreditedContractParameter>();

        // What this walk credited, for PostWalk's one count line.
        private int acceptsWalked;
        private int completionsCredited;

        /// <summary>
        /// Contract IDs that resolved to a terminal state during this walk.
        /// Used by the KSP patcher to distinguish terminal contracts that should
        /// remain in stock history from terminal contracts whose ledger row was
        /// removed by a tombstone.
        /// </summary>
        private readonly HashSet<string> terminalContracts = new HashSet<string>();

        /// <summary>
        /// Terminal action type for each contract id that resolved during this walk.
        /// This lets KSP patching distinguish a surviving retry failure from a
        /// tombstoned old-branch completion with the same stock contract guid.
        /// </summary>
        private readonly Dictionary<string, GameActionType> terminalContractActions
            = new Dictionary<string, GameActionType>();

        private readonly Dictionary<string, ContractTerminalOutcome> terminalContractOutcomes
            = new Dictionary<string, ContractTerminalOutcome>();

        /// <summary>
        /// The UT at which each terminal contract ended in this walk: the outcome row's UT,
        /// or the deadline for a contract the walk expired. The KSP patcher stamps it as
        /// the finished date of a contract it moves into stock's finished list.
        /// </summary>
        private readonly Dictionary<string, double> terminalContractUTs
            = new Dictionary<string, double>();

        /// <summary>
        /// Contract IDs whose accepted deadline expired during the current walk.
        /// Late completions for these contracts are ineffective and do not earn rewards.
        /// </summary>
        private readonly HashSet<string> deadlineExpiredContracts = new HashSet<string>();

        /// <summary>
        /// Contract IDs that reached an explicit terminal state (fail/cancel) during
        /// the current walk. Later stale completions for the same id are ineffective.
        /// </summary>
        private readonly HashSet<string> explicitlyResolvedContracts = new HashSet<string>();

        /// <summary>
        /// Earliest explicit fail/cancel UT seen by PrePass for the currently
        /// accepted lifecycle epoch. This protects replay from same-UT sort
        /// ordering where ContractComplete is processed before fail/cancel.
        /// </summary>
        private readonly Dictionary<string, double> prepassExplicitResolutionUT
            = new Dictionary<string, double>();

        /// <summary>
        /// Contract IDs whose only end in this walk is a deadline fail the pre-pass injected:
        /// no complete, fail or cancel row of the lifecycle is in the walked actions. Nothing
        /// has charged the penalty yet, so the KSP patcher leaves such a contract to stock
        /// (<see cref="GetUnchargedDeadlineFails"/>). Value = the lifecycle's accept UT.
        /// </summary>
        private readonly Dictionary<string, double> unchargedDeadlineFails
            = new Dictionary<string, double>();

        /// <summary>
        /// Mission Control slot limit. Determined by building level.
        /// Default 2 for level 1 (KSP stock).
        /// </summary>
        private int maxSlots = 2;

        /// <summary>
        /// Contract IDs already warned about for an implausible deadline during the
        /// current walk. Keeps the guard's WARN one-per-contract instead of one per
        /// dispatched action (<see cref="CheckDeadlines"/> runs on EVERY action).
        /// Cleared by <see cref="Reset"/>.
        /// </summary>
        private readonly HashSet<string> implausibleDeadlineWarned = new HashSet<string>();

        /// <summary>
        /// Pure: true when a deadline cannot possibly be a real absolute UT for a
        /// contract accepted at <paramref name="acceptUT"/> — it does not sit strictly
        /// after the accept.
        ///
        /// <para>CONTRACT-DEADLINE-CAPTURED-AS-DURATION's cheap guard. A deadline is an
        /// ABSOLUTE UT and stock only ever assigns <c>dateDeadline = dateAccepted +
        /// TimeDeadline</c> with a positive duration, so <c>deadline &lt;= acceptUT</c>
        /// is not a deadline that has passed — it is a value that was never a UT. The
        /// two consumers below refuse to act on such a value in EITHER direction: it
        /// neither expires the contract nor denies a completion its reward.</para>
        /// </summary>
        internal static bool IsImplausibleContractDeadline(double deadlineUT, double acceptUT)
        {
            if (double.IsNaN(deadlineUT))
                return false;   // open-ended, handled by the NaN path
            return !(deadlineUT > acceptUT);   // also true for NaN acceptUT
        }

        /// <summary>
        /// Returns true only when an action UT is strictly before the accepted
        /// contract deadline. The deadline boundary is non-inclusive: a
        /// ContractComplete with UT == DeadlineUT is late and must not earn
        /// completion rewards.
        ///
        /// <para>An implausible deadline (see
        /// <see cref="IsImplausibleContractDeadline"/>) is treated as open-ended, so a
        /// completion still earns its reward.</para>
        /// </summary>
        internal static bool IsBeforeContractDeadline(double actionUT, double deadlineUT, double acceptUT)
        {
            if (double.IsNaN(deadlineUT))
                return false;
            if (IsImplausibleContractDeadline(deadlineUT, acceptUT))
                return true;
            return actionUT < deadlineUT;
        }

        /// <summary>
        /// Returns true once the current UT reaches or passes a real deadline.
        /// NaN deadlines are open-ended and never expire, and so — deliberately — is an
        /// implausible one: refusing to expire a value that was never a UT is what
        /// catches the CONTRACT-DEADLINE-CAPTURED-AS-DURATION class rather than only its
        /// instance.
        /// </summary>
        internal static bool HasContractDeadlineElapsed(double currentUT, double deadlineUT, double acceptUT)
        {
            if (double.IsNaN(deadlineUT))
                return false;
            if (IsImplausibleContractDeadline(deadlineUT, acceptUT))
                return false;
            return !IsBeforeContractDeadline(currentUT, deadlineUT, acceptUT);
        }

        /// <summary>
        /// Pure: true when a <c>ContractFail</c> row at <paramref name="failUT"/> is the
        /// contract's deadline running out rather than a failure.
        ///
        /// <para>Stock reports both the same way: <c>Contract.Update</c> sets
        /// <c>State.DeadlineExpired</c> once <c>GameTime &gt;= dateDeadline</c>, and
        /// <c>SetState</c> then fires <c>GameEvents.Contract.onFailed</c> (plus
        /// <c>onFinished</c>) exactly as for <c>State.Failed</c>, so the recorded event
        /// carries no reason. The walk tells them apart by the accepted deadline (a fail
        /// at or after it is an expiry: <see cref="CheckDeadlines"/> runs before the fail
        /// is dispatched and records <see cref="ContractTerminalOutcome.DeadlineExpired"/>),
        /// and every reader of a fail row uses this same test, so an old row needs no new
        /// field. An open-ended or implausible deadline never expires.</para>
        /// </summary>
        internal static bool IsDeadlineExpiryFail(double failUT, double deadlineUT, double acceptUT)
        {
            return HasContractDeadlineElapsed(failUT, deadlineUT, acceptUT);
        }

        /// <summary>
        /// Emits the guard's one-per-contract WARN when a deadline is implausible.
        /// Returns true when the deadline was implausible (i.e. the caller must not act
        /// on it).
        /// </summary>
        private bool WarnIfImplausibleDeadline(string contractId, double deadlineUT, double acceptUT)
        {
            if (!IsImplausibleContractDeadline(deadlineUT, acceptUT))
                return false;

            string id = contractId ?? "";
            if (implausibleDeadlineWarned.Add(id))
            {
                ParsekLog.Warn(Tag,
                    $"Implausible contract deadline IGNORED: contractId='{id}' " +
                    $"deadlineUT={deadlineUT.ToString("R", IC)} is not after acceptUT=" +
                    $"{acceptUT.ToString("R", IC)}. A deadline is an ABSOLUTE UT; a value " +
                    "at or before the accept was never one (a stored DURATION is the known " +
                    "cause). Treating the contract as open-ended rather than expired.");
            }

            return true;
        }

        // ================================================================
        // IResourceModule
        // ================================================================

        /// <inheritdoc/>
        public void Reset()
        {
            int prevActive = activeContracts.Count;
            int prevCredited = creditedContracts.Count;
            int prevCreditedParameters = creditedParameters.Count;
            int prevTerminal = terminalContracts.Count;
            int prevTerminalActions = terminalContractActions.Count;
            int prevTerminalOutcomes = terminalContractOutcomes.Count;
            int prevExpired = deadlineExpiredContracts.Count;
            int prevResolved = explicitlyResolvedContracts.Count;
            int prevPrepassResolved = prepassExplicitResolutionUT.Count;

            activeContracts.Clear();
            creditedContracts.Clear();
            creditedCompletionPositions.Clear();
            creditedParameters.Clear();
            creditedParameterRows.Clear();
            parameterWitness.Clear();
            outcomeWitness.Clear();
            terminalContracts.Clear();
            terminalContractActions.Clear();
            terminalContractOutcomes.Clear();
            terminalContractUTs.Clear();
            deadlineExpiredContracts.Clear();
            explicitlyResolvedContracts.Clear();
            prepassExplicitResolutionUT.Clear();
            unchargedDeadlineFails.Clear();
            implausibleDeadlineWarned.Clear();
            acceptsWalked = 0;
            completionsCredited = 0;

            ParsekLog.Verbose(Tag,
                $"Reset: cleared {prevActive} active contracts, {prevCredited} credited contracts, " +
                $"{prevCreditedParameters} credited parameters, " +
                $"{prevTerminal} terminal contracts, {prevTerminalActions} terminal actions, " +
                $"{prevTerminalOutcomes} terminal outcomes, " +
                $"{prevExpired} deadline-expired contracts, {prevResolved} explicitly resolved contracts, " +
                $"{prevPrepassResolved} prepass explicit resolutions");
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Scans for ContractAccept actions with deadlines that expire before the
        /// walk's effective "now" without an on-time completion or explicit fail/cancel
        /// resolution. Injects synthetic ContractFail actions at the deadline UT so
        /// the recalculation walk applies failure penalties (funds + reputation).
        ///
        /// The "now" threshold is <paramref name="walkNowUT"/> when supplied — e.g. the
        /// rewind cutoff UT, so deadlines that expired between the last pre-cutoff
        /// action and the cutoff itself still produce a synthetic fail. When no cutoff
        /// is in play, "now" falls back to the last surviving action's UT (the original
        /// heuristic — correct for non-rewind walks where the end of the ledger is
        /// effectively the current time). A "walk everything" sentinel cutoff is never
        /// used as "now"; the explicit-clock overload below separates the two.
        /// </remarks>
        public bool PrePass(List<GameAction> actions, double? walkNowUT = null)
        {
            return PrePass(actions, walkNowUT, null);
        }

        /// <summary>
        /// The pre-pass with an explicit deadline clock. <paramref name="deadlineClockUT"/>,
        /// when finite, is the instant a deadline is judged against, independent of the
        /// walk's cutoff: the Re-Fly invoke walk passes <c>double.MaxValue</c> as its cutoff
        /// (walk the whole committed career) and the live UT as the clock, so a contract
        /// whose deadline is still ahead of the session and of every committed row is not
        /// failed by the horizon (design section 2.12 Rule 3). A deadline the committed rows
        /// already walk past is failed with its penalty, as every other walk of the same
        /// ledger fails it (<see cref="ResolveDeadlineClockUT"/>).
        /// </summary>
        internal bool PrePass(List<GameAction> actions, double? walkNowUT, double? deadlineClockUT)
        {
            if (actions == null || actions.Count == 0)
                return false;

            // Track accepted contracts with deadlines: contractId -> accept action
            var tracked = new Dictionary<string, GameAction>();
            var activeAcceptUT = new Dictionary<string, double>();
            var completedLate = new HashSet<string>();
            prepassExplicitResolutionUT.Clear();
            unchargedDeadlineFails.Clear();

            // Walk all actions to find unresolved contracts with deadlines
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                string id = action.ContractId;
                switch (action.Type)
                {
                    case GameActionType.ContractAccept:
                        if (id != null)
                        {
                            activeAcceptUT[id] = action.UT;
                            completedLate.Remove(id);
                            prepassExplicitResolutionUT.Remove(id);
                            if (!double.IsNaN(action.DeadlineUT))
                                tracked[id] = action;
                        }
                        break;

                    case GameActionType.ContractComplete:
                        if (id != null)
                        {
                            GameAction accept;
                            if (tracked.TryGetValue(id, out accept)
                                && (IsBeforeContractDeadline(action.UT, accept.DeadlineUT, accept.UT)
                                    || action.IsGapTakeoverRow))
                            {
                                // A takeover row dates at the reinstall what stock already
                                // settled in the gap (penalty included): never a synthetic fail.
                                tracked.Remove(id);
                            }
                            else
                            {
                                completedLate.Add(id);
                            }
                        }
                        break;

                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        // Explicit resolution already applies its own penalty; after
                        // deadline it must not receive an additional synthetic fail.
                        if (id != null)
                        {
                            double acceptUT;
                            if (activeAcceptUT.TryGetValue(id, out acceptUT)
                                && action.UT >= acceptUT)
                            {
                                double existing;
                                if (!prepassExplicitResolutionUT.TryGetValue(id, out existing)
                                    || action.UT < existing)
                                {
                                    prepassExplicitResolutionUT[id] = action.UT;
                                }
                            }
                            tracked.Remove(id);
                        }
                        break;
                }
            }

            // Effective "now" for deadline comparisons:
            //   - Rewind path: walkNowUT is the cutoff — actions after the cutoff are
            //     filtered out by the engine before this runs, but we still need to
            //     synthesize fails for deadlines that fell between the last pre-cutoff
            //     action and the cutoff itself.
            //   - Non-rewind path: walkNowUT is null; use the last surviving action's
            //     UT (the original behavior).
            double lastActionUT = actions[actions.Count - 1].UT;
            string nowSource;
            double nowUT = ResolveDeadlineClockUT(walkNowUT, deadlineClockUT, lastActionUT, out nowSource);
            int injected = 0;
            int heldForGap = 0;
            GapTakeoverRecord gap = Ledger.OpenGapTakeover;
            bool gapContractsPending = gap != null && !gap.IsCategoryCaptured(GapTakeoverRecord.Contracts);

            foreach (var kvp in tracked)
            {
                var accept = kvp.Value;
                if (WarnIfImplausibleDeadline(accept.ContractId, accept.DeadlineUT, accept.UT))
                    continue;
                if (gapContractsPending && IsDeadlineHeldForGapTakeover(accept.DeadlineUT, gap.LastParsekSaveUT))
                {
                    // Stock already settled a deadline that fell while Parsek was uninstalled;
                    // until the contract takeover reads how, a synthetic fail would write the
                    // pools down for a penalty stock may never have charged (review item 1).
                    heldForGap++;
                    continue;
                }
                if (HasContractDeadlineElapsed(nowUT, accept.DeadlineUT, accept.UT))
                {
                    var syntheticFail = new GameAction
                    {
                        Type = GameActionType.ContractFail,
                        UT = accept.DeadlineUT,
                        ContractId = accept.ContractId,
                        FundsPenalty = accept.FundsPenalty,
                        RepPenalty = accept.RepPenalty,
                        RecordingId = accept.RecordingId
                    };
                    actions.Add(syntheticFail);
                    injected++;
                    if (accept.ContractId != null && !completedLate.Contains(accept.ContractId))
                        unchargedDeadlineFails[accept.ContractId] = accept.UT;

                    ParsekLog.Info(Tag,
                        $"PrePass: injected synthetic ContractFail for contractId='{accept.ContractId}' " +
                        $"at deadlineUT={accept.DeadlineUT.ToString("R", IC)} fundsPenalty={accept.FundsPenalty.ToString("R", IC)} " +
                        $"repPenalty={accept.RepPenalty.ToString("R", IC)} (nowUT={nowUT.ToString("R", IC)} source={nowSource})");
                }
            }

            if (heldForGap > 0)
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    $"PrePass: held {heldForGap.ToString(IC)} synthetic ContractFail(s) whose deadline fell in the " +
                    $"uninstall gap of takeover {gap.Id} (after lastParsekSaveUT={gap.LastParsekSaveUT.ToString("R", IC)}) " +
                    "until its contracts are taken over");

            if (injected > 0)
            {
                ParsekLog.Info(Tag,
                    $"PrePass: injected {injected.ToString(IC)} synthetic ContractFail action(s) for expired deadlines " +
                    $"(nowUT={nowUT.ToString("R", IC)} source={nowSource})");
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: no expired deadline contracts found " +
                    $"(tracked={tracked.Count}, nowUT={nowUT}, source={nowSource})");
            }

            // Signal the engine to re-sort only when we actually injected a synthetic
            // action; a no-injection pre-pass leaves the sorted list intact.
            return injected > 0;
        }

        /// <summary>
        /// Pure: the instant the pre-pass judges deadlines against, and its source label.
        /// A finite <paramref name="deadlineClockUT"/> is used with the last surviving
        /// action's UT, whichever is later (<c>clock</c> or <c>lastActionUT</c>); else a
        /// finite cutoff that is not a "walk everything" sentinel (<c>cutoff</c>); else the
        /// last surviving action's UT (<c>lastActionUT</c>). A sentinel cutoff is a horizon,
        /// never a clock: judging deadlines against it would fail every deadline contract.
        /// The clock never moves the judgement before the last walked row:
        /// <see cref="ProcessAction"/> runs <see cref="CheckDeadlines"/> at every row's UT, so
        /// a contract whose deadline a later committed row walks past leaves the active set
        /// there, and only a fail row (recorded, or synthesized here) charges its penalty.
        /// Judged at the clock alone, that contract ended with no penalty, and the next walk
        /// of the same ledger without a clock charged it (todo
        /// REFLY-WALK-DEADLINE-EXPIRES-CONTRACT-WITHOUT-PENALTY).
        /// </summary>
        internal static double ResolveDeadlineClockUT(
            double? walkNowUT, double? deadlineClockUT, double lastActionUT, out string source)
        {
            if (deadlineClockUT.HasValue
                && !double.IsNaN(deadlineClockUT.Value)
                && !double.IsInfinity(deadlineClockUT.Value)
                && !KerbalsModule.IsNoTimeFilterCutoff(deadlineClockUT.Value))
            {
                if (lastActionUT > deadlineClockUT.Value)
                {
                    source = "lastActionUT";
                    return lastActionUT;
                }
                source = "clock";
                return deadlineClockUT.Value;
            }
            if (walkNowUT.HasValue
                && !double.IsNaN(walkNowUT.Value)
                && !double.IsInfinity(walkNowUT.Value)
                && !KerbalsModule.IsNoTimeFilterCutoff(walkNowUT.Value))
            {
                source = "cutoff";
                return walkNowUT.Value;
            }
            source = "lastActionUT";
            return lastActionUT;
        }

        /// <inheritdoc/>
        public void ProcessAction(GameAction action)
        {
            CheckDeadlines(action.UT);

            switch (action.Type)
            {
                case GameActionType.ContractAccept:
                    ProcessAccept(action);
                    break;
                case GameActionType.ContractComplete:
                    ProcessComplete(action);
                    break;
                case GameActionType.ContractParameterComplete:
                    ProcessParameterComplete(action);
                    break;
                case GameActionType.ContractFail:
                    ProcessFail(action);
                    break;
                case GameActionType.ContractCancel:
                    ProcessCancel(action);
                    break;
                // All other action types: ignore silently
            }
        }

        // ================================================================
        // Contract state transitions
        // ================================================================

        private void ProcessAccept(GameAction action)
        {
            string id = action.ContractId ?? "";

            if (activeContracts.ContainsKey(id))
            {
                ParsekLog.Warn(Tag,
                    $"Accept: contractId='{id}' already active, overwriting previous accept");
            }

            activeContracts[id] = action;
            terminalContracts.Remove(id);
            terminalContractActions.Remove(id);
            terminalContractOutcomes.Remove(id);
            terminalContractUTs.Remove(id);
            deadlineExpiredContracts.Remove(id);
            explicitlyResolvedContracts.Remove(id);

            // Advance funds flow to Funds module via action.AdvanceFunds —
            // the Funds module reads that field from the action directly.

            acceptsWalked++;
            ParsekLog.Verbose(Tag,
                $"Accept: contractId='{id}' type='{action.ContractType}' " +
                $"title='{action.ContractTitle}' advance={action.AdvanceFunds} " +
                $"activeSlots={activeContracts.Count}/{maxSlots}");
        }

        private void ProcessComplete(GameAction action)
        {
            string id = action.ContractId ?? "";

            if (creditedContracts.Contains(id))
            {
                // Duplicate completion — rewards zeroed
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractAlreadyCompleted;
                ConsiderRewardTakeBack(action, id, CompletionWitness(id));

                ParsekLog.Info(Tag,
                    $"Complete: contractId='{id}' effective=false (already credited), " +
                    $"rewards zeroed");
            }
            else if (deadlineExpiredContracts.Contains(id))
            {
                // Deadline failure already resolved this contract; rewards zeroed.
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractDeadlinePassed;
                // Never taken back: stock keeps the contract's own deadline across a rewind, so
                // a reward it paid past the walk's deadline is a deadline disagreement, not a
                // forgotten outcome (design 3.15 step 5).
                ConsiderRewardTakeBack(action, id, null);

                ParsekLog.Info(Tag,
                    $"Complete: contractId='{id}' effective=false (deadline expired), " +
                    $"rewards zeroed");
            }
            else if (explicitlyResolvedContracts.Contains(id))
            {
                // Explicit fail/cancel already resolved this contract; rewards zeroed.
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractAlreadyResolved;
                ConsiderRewardTakeBack(action, id, LatestOutcomeWitness(id));

                ParsekLog.Info(Tag,
                    $"Complete: contractId='{id}' effective=false (explicitly resolved), " +
                    $"rewards zeroed");
            }
            else if (HasPrepassExplicitResolutionAtOrBefore(id, action.UT))
            {
                // SortActions processes ContractComplete before ContractFail/Cancel
                // at the same UT. PrePass sees the whole walk and makes that
                // same-tick explicit terminal state authoritative.
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractAlreadyResolved;

                ParsekLog.Info(Tag,
                    $"Complete: contractId='{id}' effective=false " +
                    $"(explicitly resolved at same/prior UT), rewards zeroed");
            }
            else
            {
                // First completion — credit awarded
                action.Effective = true;
                action.NotCountedReason = GameActionNotCountedReason.None;
                creditedContracts.Add(id);
                creditedCompletionPositions[id] = new CompletionWalkPosition
                {
                    UT = action.UT,
                    CaptureSequence = action.CaptureSequence
                };
                terminalContracts.Add(id);
                terminalContractActions[id] = GameActionType.ContractComplete;
                terminalContractOutcomes[id] = ContractTerminalOutcome.Completed;
                terminalContractUTs[id] = action.UT;
                outcomeWitness[id] = IdentityWitness.Of(action, "completion of contract '" + id + "'");

                completionsCredited++;
                ParsekLog.Verbose(Tag,
                    $"Complete: contractId='{id}' effective=true, " +
                    $"fundsReward={action.FundsReward} repReward={action.RepReward} " +
                    $"scienceReward={action.ScienceReward}");
            }

            // Slot freed regardless of effective status
            bool wasActive = activeContracts.Remove(id);

            ParsekLog.Verbose(Tag,
                $"Complete: slot freed for contractId='{id}', " +
                $"wasActive={wasActive}, " +
                $"activeSlots={activeContracts.Count}/{maxSlots}");
        }

        /// <summary>The <see cref="creditedParameters"/> key: <c>contractId|parameterId</c>.</summary>
        internal static string ContractParameterCreditKey(string contractId, string parameterId)
        {
            return (contractId ?? "") + "|" + (parameterId ?? "");
        }

        /// <summary>
        /// Pure: true when a parameter row the walk reaches after its contract's credited
        /// completion really comes after it, so it is not counted (design 8.3, 3.15 step 1).
        /// A later UT is after. At the SAME UT, stock pays a contract's parameters before its
        /// contract-level reward, so the parameter is after only when both rows carry a capture
        /// sequence and the parameter's is higher; a row with no capture order (0 or negative,
        /// an older capture) at the completion's UT is taken as paid before it.
        /// </summary>
        internal static bool IsParameterAfterContractCompletion(
            double parameterUT, long parameterCaptureSequence,
            double completionUT, long completionCaptureSequence)
        {
            if (parameterUT > completionUT)
                return true;
            if (parameterUT < completionUT)
                return false;
            return parameterCaptureSequence > 0
                && completionCaptureSequence > 0
                && parameterCaptureSequence > completionCaptureSequence;
        }

        /// <summary>
        /// Pure: true when stock paid a parameter before the row that ends its contract was
        /// captured. Such a row walks after the end only because a rewind let the player end
        /// the contract earlier on the timeline, so its reward was really earned and stays
        /// (design 8.3; a later action never lowers what the timeline earned, 3.5). Both rows
        /// need a capture number; without one the walk order decides, as before.
        /// </summary>
        internal static bool WasPaidBeforeTheEndWasCaptured(long parameterCaptureSequence, long endCaptureSequence)
        {
            return parameterCaptureSequence > 0 && endCaptureSequence > parameterCaptureSequence;
        }

        /// <summary>
        /// A contract parameter's own reward (ContractParameterComplete). Counted once per
        /// (contract, parameter), and not when the walk already ended the contract: its credited
        /// completion earlier in the walk order (UT, then capture sequence; see
        /// <see cref="IsParameterAfterContractCompletion"/>), a deadline failure, or an explicit
        /// fail / cancel processed earlier, unless stock paid it before that completion, fail or
        /// cancel was captured (<see cref="WasPaidBeforeTheEndWasCaptured"/>). Stock pays a parameter only while its contract is
        /// Active. The contract's slot and terminal state are untouched; they belong to the
        /// contract-level rows. A fail at the SAME UT sorts after this earning row, so it does
        /// not zero it (stock pays a parameter that completes in the tick its contract fails).
        /// </summary>
        private void ProcessParameterComplete(GameAction action)
        {
            string id = action.ContractId ?? "";
            string paramId = action.ContractParameterId ?? "";
            string key = ContractParameterCreditKey(id, paramId);

            CompletionWalkPosition completion;
            bool contractCompleted = creditedCompletionPositions.TryGetValue(id, out completion);
            IdentityWitness endedBy;
            bool earnedBeforeTheEnd = outcomeWitness.TryGetValue(id, out endedBy)
                && WasPaidBeforeTheEndWasCaptured(action.CaptureSequence, endedBy.CaptureSequence);

            if (creditedParameters.Contains(key))
            {
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractAlreadyCompleted;
                IdentityWitness paramWitness;
                ConsiderRewardTakeBack(action, id,
                    parameterWitness.TryGetValue(key, out paramWitness) ? paramWitness : (IdentityWitness?)null);
                ParsekLog.Info(Tag,
                    $"ParameterComplete: contractId='{id}' param='{paramId}' effective=false (already credited), " +
                    $"rewards zeroed");
            }
            else if (contractCompleted && !earnedBeforeTheEnd
                && IsParameterAfterContractCompletion(
                    action.UT, action.CaptureSequence, completion.UT, completion.CaptureSequence))
            {
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractParameterAfterCompletion;
                ConsiderRewardTakeBack(action, id, CompletionWitness(id));
                ParsekLog.Info(Tag,
                    $"ParameterComplete: contractId='{id}' param='{paramId}' effective=false " +
                    $"(contract already completed earlier in the walk at ut={completion.UT.ToString("R", IC)} " +
                    $"cseq={completion.CaptureSequence.ToString(IC)}; parameter ut={action.UT.ToString("R", IC)} " +
                    $"cseq={action.CaptureSequence.ToString(IC)}), rewards zeroed; " +
                    LedgerEventIdentityRegistry.Describe(action));
            }
            else if (deadlineExpiredContracts.Contains(id))
            {
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractDeadlinePassed;
                // Never taken back (a deadline disagreement, see ProcessComplete).
                ConsiderRewardTakeBack(action, id, null);
                ParsekLog.Info(Tag,
                    $"ParameterComplete: contractId='{id}' param='{paramId}' effective=false (deadline expired), " +
                    $"rewards zeroed");
            }
            else if (explicitlyResolvedContracts.Contains(id) && !earnedBeforeTheEnd)
            {
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.ContractAlreadyResolved;
                ConsiderRewardTakeBack(action, id, LatestOutcomeWitness(id));
                ParsekLog.Info(Tag,
                    $"ParameterComplete: contractId='{id}' param='{paramId}' effective=false (explicitly resolved), " +
                    $"rewards zeroed");
            }
            else
            {
                action.Effective = true;
                action.NotCountedReason = GameActionNotCountedReason.None;
                creditedParameters.Add(key);
                parameterWitness[key] = IdentityWitness.Of(action,
                    "parameter '" + paramId + "' of contract '" + id + "'");
                creditedParameterRows.Add(new CreditedContractParameter
                {
                    ContractId = id,
                    ParameterId = paramId,
                    UT = action.UT
                });
                ParsekLog.Verbose(Tag,
                    $"ParameterComplete: contractId='{id}' param='{paramId}' effective=true, " +
                    $"fundsReward={action.FundsReward} repReward={action.RepReward} " +
                    $"scienceReward={action.ScienceReward}" +
                    (earnedBeforeTheEnd
                        ? $" (paid at cseq={action.CaptureSequence.ToString(IC)}, before the contract's earlier end " +
                          $"at ut={endedBy.UT.ToString("R", IC)} cseq={endedBy.CaptureSequence.ToString(IC)} was captured)"
                        : contractCompleted
                        ? $" (walked after its contract's completion at ut={completion.UT.ToString("R", IC)} " +
                          $"but not captured after it: stock pays parameters before the contract)"
                        : ""));
            }
        }

        /// <summary>
        /// Checks all active contracts for deadline expiration at the given UT.
        /// Any contract whose DeadlineUT &lt;= currentUT (and is neither NaN nor
        /// implausible — see <see cref="IsImplausibleContractDeadline"/>) is removed
        /// from activeContracts (slot freed). Returns the list of expired contract IDs.
        /// </summary>
        internal List<string> CheckDeadlines(double currentUT)
        {
            List<string> expired = null;

            foreach (var kvp in activeContracts)
            {
                double deadline = kvp.Value.DeadlineUT;
                double acceptUT = kvp.Value.UT;
                if (WarnIfImplausibleDeadline(kvp.Key, deadline, acceptUT))
                    continue;
                if (HasContractDeadlineElapsed(currentUT, deadline, acceptUT))
                {
                    if (expired == null)
                        expired = new List<string>();
                    expired.Add(kvp.Key);
                }
            }

            if (expired != null)
            {
                for (int i = 0; i < expired.Count; i++)
                {
                    string id = expired[i];
                    GameAction expiredAccept;
                    if (activeContracts.TryGetValue(id, out expiredAccept) && expiredAccept != null)
                        terminalContractUTs[id] = expiredAccept.DeadlineUT;
                    activeContracts.Remove(id);
                    terminalContracts.Add(id);
                    terminalContractActions[id] = GameActionType.ContractFail;
                    deadlineExpiredContracts.Add(id);
                    terminalContractOutcomes[id] = ContractTerminalOutcome.DeadlineExpired;
                    // A deadline expiry is no witness: stock keeps the deadline across a rewind,
                    // so nothing after it was paid because stock forgot it (design 3.15 step 5).
                    outcomeWitness.Remove(id);

                    ParsekLog.Info(Tag,
                        $"DeadlineExpired: contractId='{id}' deadline passed at currentUT={currentUT}, " +
                        $"slot freed, activeSlots={activeContracts.Count}/{maxSlots}");
                }
            }

            return expired ?? new List<string>();
        }

        private void ProcessFail(GameAction action)
        {
            string id = action.ContractId ?? "";

            if (TrySkipResolutionOfResolvedContract(action, id, "Fail"))
                return;

            bool wasActive = activeContracts.Remove(id);
            terminalContracts.Add(id);
            terminalContractActions[id] = GameActionType.ContractFail;
            terminalContractOutcomes[id] = deadlineExpiredContracts.Contains(id)
                ? ContractTerminalOutcome.DeadlineExpired
                : ContractTerminalOutcome.Failed;
            if (!deadlineExpiredContracts.Contains(id) || !terminalContractUTs.ContainsKey(id))
                terminalContractUTs[id] = action.UT;
            explicitlyResolvedContracts.Add(id);
            // The fail row is the outcome's witness when stock really recorded it. A fail the
            // walk synthesized at its own deadline, or one an older build captured, is not: a
            // repeat after a deadline the walk and stock disagree on is never taken back.
            if (!deadlineExpiredContracts.Contains(id)
                || (action.CaptureSequence > 0 && !action.ParsekAuthored))
                outcomeWitness[id] = IdentityWitness.Of(action, "fail of contract '" + id + "'");
            else
                outcomeWitness.Remove(id);

            ParsekLog.Info(Tag,
                $"Fail: contractId='{id}' fundsPenalty={action.FundsPenalty} " +
                $"repPenalty={action.RepPenalty} " +
                $"wasActive={wasActive} " +
                $"activeSlots={activeContracts.Count}/{maxSlots}");
        }

        /// <summary>
        /// Pure: the terminal state that already ended the contract's current lifecycle
        /// in this walk, or null when a fail / cancel row still applies. Stock charges a
        /// fail or cancel penalty once, on the transition out of Active; a completed,
        /// failed or cancelled contract cannot be failed or cancelled again. A deadline
        /// expiry found by <see cref="CheckDeadlines"/> is NOT a charged resolution: its
        /// penalty is carried by the fail row that follows it (the recorded one, or the
        /// PrePass synthetic one), so that row still applies.
        ///
        /// <para>Only POSITIVE knowledge skips a row. A fail / cancel of a contract the walk
        /// never saw accepted (accepted before the ledger began) still charges, as stock
        /// did.</para>
        /// </summary>
        internal static string ResolvePriorContractResolution(
            bool explicitlyResolved, bool hasOutcome, ContractTerminalOutcome outcome)
        {
            if (!hasOutcome)
                return explicitlyResolved ? "resolved" : null;
            if (outcome == ContractTerminalOutcome.Completed)
                return "completed";
            if (!explicitlyResolved)
                return null;   // deadline expiry only: the penalty row is still due
            switch (outcome)
            {
                case ContractTerminalOutcome.Failed: return "failed";
                case ContractTerminalOutcome.Cancelled: return "cancelled";
                case ContractTerminalOutcome.DeadlineExpired: return "failed at its deadline";
                case ContractTerminalOutcome.RequirementsLost: return "ended (requirements no longer met)";
                default: return "resolved";
            }
        }

        /// <summary>
        /// Marks a fail / cancel row ineffective (no funds or reputation penalty, no change
        /// to the contract's terminal state) when the contract's current lifecycle already
        /// ended earlier in the walk. The first resolution stays the contract's terminal
        /// outcome, which is the state stock holds. Returns true when the row was skipped.
        /// </summary>
        private bool TrySkipResolutionOfResolvedContract(GameAction action, string id, string label)
        {
            // Rows with no contract id share the "" key; they carry no identity to match.
            if (string.IsNullOrEmpty(action.ContractId))
                return false;

            ContractTerminalOutcome outcome;
            bool hasOutcome = terminalContractOutcomes.TryGetValue(id, out outcome);
            string prior = ResolvePriorContractResolution(
                explicitlyResolvedContracts.Contains(id), hasOutcome, outcome);
            if (prior == null)
                return false;

            action.Effective = false;
            action.NotCountedReason = GameActionNotCountedReason.ContractOutcomeAfterEnd;
            IdentityWitness? ended = hasOutcome && outcome == ContractTerminalOutcome.Completed
                ? CompletionWitness(id)
                : LatestOutcomeWitness(id);
            if (ended.HasValue && StockShadowTakeBack.ShouldTakeBackWholeRow(action, ended.Value))
            {
                // Stock charged the penalty again for a contract the timeline already ended:
                // the take-back gives it back (a negative take-back).
                action.TakeBackFunds = -action.FundsPenalty;
                action.TakeBackRep = -action.RepPenalty;
                LogTakeBack(action, id);
            }
            ParsekLog.Info(Tag,
                $"{label}: contractId='{id}' effective=false (already {prior} earlier in the walk), " +
                $"penalties not charged: fundsPenalty={action.FundsPenalty.ToString("R", IC)} " +
                $"repPenalty={action.RepPenalty.ToString("R", IC)} " +
                $"ut={action.UT.ToString("R", IC)} recording={action.RecordingId ?? "(none)"}");
            return true;
        }

        private IdentityWitness? CompletionWitness(string id)
        {
            CompletionWalkPosition completion;
            if (!creditedCompletionPositions.TryGetValue(id, out completion))
                return null;
            return IdentityWitness.At(completion.UT, completion.CaptureSequence,
                "completion of contract '" + id + "'");
        }

        private IdentityWitness? LatestOutcomeWitness(string id)
        {
            IdentityWitness w;
            return outcomeWitness.TryGetValue(id, out w) ? w : (IdentityWitness?)null;
        }

        /// <summary>
        /// Take-back for a contract or parameter reward row the walk does not count for an
        /// identity reason (design 3.15 step 5): when its witness is one stock's state had
        /// forgotten, the captured reward (gross, never a strategy share) is what stock paid
        /// again. A row with no witness (a same-UT resolution only the pre-pass knows) keeps
        /// today's behaviour.
        /// </summary>
        private static void ConsiderRewardTakeBack(GameAction action, string id, IdentityWitness? witness)
        {
            // A takeover row pays nothing, and what stock paid in the gap is in the pool change.
            if (action.IsGapTakeoverRow)
                return;
            if (!witness.HasValue || !StockShadowTakeBack.ShouldTakeBackWholeRow(action, witness.Value))
                return;
            action.TakeBackFunds = action.FundsReward;
            action.TakeBackRep = action.RepReward;
            action.TakeBackScience = action.ScienceReward;
            LogTakeBack(action, id);
        }

        private static void LogTakeBack(GameAction action, string id)
        {
            ParsekLog.Verbose(Tag,
                $"{action.Type}: contractId='{id}'{FundsModule.FormatParameterSuffix(action)} " +
                $"actionId={action.ActionId ?? "(none)"} repeats an identity a rewind made stock forget " +
                $"({action.TakeBackWitness}): take-back funds={action.TakeBackFunds.ToString("R", IC)} " +
                $"rep={action.TakeBackRep.ToString("R", IC)} sci={action.TakeBackScience.ToString("R", IC)}");
        }

        /// <summary>
        /// Pure: whether a deadline lies after the last save Parsek wrote before an uninstall
        /// gap, so stock (not the walk) settled it while the contract takeover is pending.
        /// </summary>
        internal static bool IsDeadlineHeldForGapTakeover(double deadlineUT, double lastParsekSaveUT)
        {
            return !double.IsNaN(deadlineUT) && !double.IsNaN(lastParsekSaveUT) && deadlineUT > lastParsekSaveUT;
        }

        private bool HasPrepassExplicitResolutionAtOrBefore(string contractId, double completeUT)
        {
            if (string.IsNullOrEmpty(contractId))
                return false;

            double resolutionUT;
            return prepassExplicitResolutionUT.TryGetValue(contractId, out resolutionUT)
                && resolutionUT <= completeUT;
        }

        private void ProcessCancel(GameAction action)
        {
            string id = action.ContractId ?? "";

            if (TrySkipResolutionOfResolvedContract(action, id, "Cancel"))
                return;

            bool wasActive = activeContracts.Remove(id);
            terminalContracts.Add(id);
            terminalContractActions[id] = GameActionType.ContractCancel;
            terminalContractOutcomes[id] = action.ContractRequirementsLost
                ? ContractTerminalOutcome.RequirementsLost
                : ContractTerminalOutcome.Cancelled;
            terminalContractUTs[id] = action.UT;
            explicitlyResolvedContracts.Add(id);
            outcomeWitness[id] = IdentityWitness.Of(action, "cancel of contract '" + id + "'");

            ParsekLog.Info(Tag,
                $"Cancel: contractId='{id}' fundsPenalty={action.FundsPenalty} " +
                $"repPenalty={action.RepPenalty} " +
                $"requirementsLost={action.ContractRequirementsLost} " +
                $"wasActive={wasActive} " +
                $"activeSlots={activeContracts.Count}/{maxSlots}");
        }

        // ================================================================
        // Queries
        // ================================================================

        /// <summary>
        /// Returns the number of currently active (reserved, unresolved) contracts.
        /// At UT=0 reservation: all accepted and unresolved contracts count.
        /// </summary>
        internal int GetActiveContractCount()
        {
            return activeContracts.Count;
        }

        /// <summary>
        /// Returns available Mission Control slots (maxSlots - active contracts).
        /// Can be negative if over-subscribed (e.g., facility downgrade).
        /// </summary>
        internal int GetAvailableSlots()
        {
            return maxSlots - activeContracts.Count;
        }

        /// <summary>
        /// Returns true if the given contract has been effectively completed
        /// (once-ever semantics — first completion on the timeline).
        /// </summary>
        internal bool IsContractCredited(string contractId)
        {
            return creditedContracts.Contains(contractId ?? "");
        }

        /// <summary>
        /// Returns the set of contract IDs currently active (accepted but not yet
        /// resolved). Used by KspStatePatcher to determine which contracts to restore.
        /// </summary>
        internal IReadOnlyCollection<string> GetActiveContractIds()
        {
            return activeContracts.Keys;
        }

        /// <summary>
        /// The UT of the accept row that made <paramref name="contractId"/> active, or NaN
        /// when it is not active. A walk past now (the Re-Fly session's full-timeline walk)
        /// leaves contracts active whose accept the committed timeline makes only later;
        /// <see cref="KspStatePatcher.SelectContractsAcceptedByNow"/> reads this to keep them
        /// out of stock until the clock reaches the accept.
        /// </summary>
        internal double GetActiveContractAcceptUT(string contractId)
        {
            GameAction accept;
            return activeContracts.TryGetValue(contractId ?? "", out accept) && accept != null
                ? accept.UT
                : double.NaN;
        }

        /// <summary>
        /// Returns the set of contract IDs that resolved to terminal state during
        /// the current walk. Used by KSP state patching to remove only terminal
        /// stock contracts that no longer have terminal ledger support.
        /// </summary>
        /// <summary>The parameter rows the walk credited, in walk order (see
        /// <see cref="creditedParameterRows"/>).</summary>
        internal IReadOnlyList<CreditedContractParameter> GetCreditedParameters()
        {
            return creditedParameterRows;
        }

        internal IReadOnlyCollection<string> GetTerminalContractIds()
        {
            return terminalContracts;
        }

        /// <summary>
        /// Returns terminal action types keyed by contract id for contracts resolved
        /// during the current walk. Used by the KSP patcher to avoid preserving a
        /// tombstoned terminal row just because a retry produced a different
        /// surviving terminal outcome for the same contract id.
        /// </summary>
        internal IReadOnlyDictionary<string, GameActionType> GetTerminalContractActionTypes()
        {
            return terminalContractActions;
        }

        /// <summary>
        /// Returns terminal outcomes keyed by contract id for contracts resolved
        /// during the current walk. Unlike the action type map, this distinguishes
        /// explicit failures from deadline-expired failures, including preserving
        /// a prior deadline-expired classification when a later fail action for
        /// the same contract is processed in the same walk.
        /// </summary>
        internal IReadOnlyDictionary<string, ContractTerminalOutcome> GetTerminalContractOutcomes()
        {
            return terminalContractOutcomes;
        }

        /// <summary>
        /// The contracts this walk ended by an injected deadline fail alone, with the UT each
        /// was accepted at. That row moves no
        /// pool because stock files its own fail row when it charges the penalty, so a live one
        /// must stay in stock's list until stock expires it (design 8.6;
        /// <see cref="KspStatePatcher.AddUnchargedDeadlineKeeps"/>).
        /// </summary>
        internal IReadOnlyDictionary<string, double> GetUnchargedDeadlineFails()
        {
            return unchargedDeadlineFails;
        }

        /// <summary>
        /// Returns the UT each terminal contract ended at in the current walk (see
        /// <see cref="terminalContractUTs"/>); a contract missing here has no known end UT.
        /// </summary>
        internal IReadOnlyDictionary<string, double> GetTerminalContractUTs()
        {
            return terminalContractUTs;
        }

        /// <summary>
        /// Sets the max slot count. Used for testing and facility-level changes.
        /// </summary>
        internal void SetMaxSlots(int max)
        {
            maxSlots = max;
            ParsekLog.Verbose(Tag, $"SetMaxSlots: maxSlots={maxSlots}");
        }

        public IResourceModule CreateProjectionClone()
        {
            var clone = new ContractsModule();
            clone.maxSlots = maxSlots;
            return clone;
        }

        /// <summary>One count line for the accepts, completions and parameters the walk credited:
        /// their own lines are Verbose, because every walk repeats them for every contract of
        /// the career.</summary>
        public void PostWalk()
        {
            if (acceptsWalked == 0 && completionsCredited == 0 && creditedParameterRows.Count == 0)
                return;
            ParsekLog.Info(Tag,
                $"Walk credited: accepts={acceptsWalked.ToString(IC)} " +
                $"completions={completionsCredited.ToString(IC)} " +
                $"parameters={creditedParameterRows.Count.ToString(IC)} " +
                $"activeSlots={activeContracts.Count.ToString(IC)}/{maxSlots.ToString(IC)}");
        }
    }
}
