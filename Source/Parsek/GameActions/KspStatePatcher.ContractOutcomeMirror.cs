using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Contracts;

namespace Parsek
{
    // The live mirror of a contract's committed end (design 3.15 step 5, prevention; todo
    // CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK): while the KSP patch is deferred, an Active
    // stock contract the committed timeline already completed, failed or cancelled at or
    // before the clock leaves stock's active list and goes into its finished list the way the
    // full patch files it, so a flight cannot complete it (and be paid) a second time.
    internal static partial class KspStatePatcher
    {
        /// <summary>One live stock contract, as the outcome mirror plans against it.</summary>
        internal struct LiveContractEntry
        {
            public Guid Id;
            public Contract.State State;
            /// <summary>Stock's <c>DateAccepted</c>; NaN or not positive when unknown.</summary>
            public double DateAccepted;
        }

        /// <summary>What the outcome mirror does to stock's lists, in the full patch's terms.</summary>
        internal sealed class ContractOutcomeClosurePlan
        {
            /// <summary>The Active entries that leave stock's active list.</summary>
            internal readonly HashSet<ContractRemovalKey> ToRemove = new HashSet<ContractRemovalKey>();
            internal readonly HashSet<Guid> TerminalIds = new HashSet<Guid>();
            internal readonly Dictionary<Guid, ContractTerminalOutcome> OutcomeById =
                new Dictionary<Guid, ContractTerminalOutcome>();
            internal readonly Dictionary<Guid, double> UtById = new Dictionary<Guid, double>();
            /// <summary>Active contracts whose committed ends all belong to an earlier lifecycle
            /// (before the live contract's own accept date).</summary>
            internal int EarlierLifecycle;
            /// <summary>Active contracts with a committed end only after the clock.</summary>
            internal int OutcomeLater;
        }

        /// <summary>
        /// Pure: which Active stock contracts the committed timeline already ended at or before
        /// <paramref name="clockUT"/>. Per Active entry, the earliest committed end of its guid
        /// that is at or before the clock (with the accept tolerance) and not before the live
        /// contract's own accept date (less the same tolerance): an end of an EARLIER lifecycle of
        /// a re-accepted contract never closes the new one, the bound
        /// <c>ContractEarlyFailPatch.ShouldAllowFail</c> reads. A contract a rewind restored
        /// keeps its original accept date, so its committed end still closes it. Offered and
        /// finished entries are never touched. No real clock: nothing planned.
        /// </summary>
        internal static ContractOutcomeClosurePlan PlanCommittedContractOutcomeClosures(
            IReadOnlyList<LiveContractEntry> current,
            IReadOnlyList<CommittedContractOutcome> outcomes,
            double clockUT)
        {
            var plan = new ContractOutcomeClosurePlan();
            if (current == null || current.Count == 0 || outcomes == null || outcomes.Count == 0
                || !IsRealClock(clockUT))
                return plan;

            var byId = new Dictionary<Guid, List<CommittedContractOutcome>>();
            for (int i = 0; i < outcomes.Count; i++)
            {
                Guid id;
                if (string.IsNullOrEmpty(outcomes[i].ContractId) || !Guid.TryParse(outcomes[i].ContractId, out id))
                    continue;
                List<CommittedContractOutcome> list;
                if (!byId.TryGetValue(id, out list))
                {
                    list = new List<CommittedContractOutcome>();
                    byId[id] = list;
                }
                list.Add(outcomes[i]);
            }

            for (int i = 0; i < current.Count; i++)
            {
                LiveContractEntry entry = current[i];
                if (entry.State != Contract.State.Active || plan.TerminalIds.Contains(entry.Id))
                    continue;
                List<CommittedContractOutcome> ends;
                if (!byId.TryGetValue(entry.Id, out ends))
                    continue;
                bool hasAcceptBound = !double.IsNaN(entry.DateAccepted) && !double.IsInfinity(entry.DateAccepted)
                    && entry.DateAccepted > 0.0;
                bool sawEarlier = false;
                bool sawLater = false;
                bool found = false;
                CommittedContractOutcome best = default(CommittedContractOutcome);
                for (int k = 0; k < ends.Count; k++)
                {
                    CommittedContractOutcome end = ends[k];
                    if (double.IsNaN(end.UT) || double.IsInfinity(end.UT))
                        continue;
                    if (end.UT > clockUT + ContractAcceptClockToleranceSeconds)
                    {
                        sawLater = true;
                        continue;
                    }
                    if (hasAcceptBound && end.UT < entry.DateAccepted - ContractAcceptClockToleranceSeconds)
                    {
                        sawEarlier = true;
                        continue;
                    }
                    if (!found || end.UT < best.UT)
                    {
                        best = end;
                        found = true;
                    }
                }
                if (!found)
                {
                    if (sawEarlier) plan.EarlierLifecycle++;
                    else if (sawLater) plan.OutcomeLater++;
                    continue;
                }
                plan.ToRemove.Add(new ContractRemovalKey { Id = entry.Id, State = entry.State });
                plan.TerminalIds.Add(entry.Id);
                plan.OutcomeById[entry.Id] = best.Outcome;
                plan.UtById[entry.Id] = best.UT;
            }
            return plan;
        }

        /// <summary>
        /// True when the outcome mirror may read stock's contract lists: no contract system in
        /// this scene (nothing to wait for), or one that has loaded the save's contracts.
        /// Always true while Unity calls are suppressed for testing.
        /// </summary>
        internal static bool IsContractSystemReadyForMirror()
        {
            if (SuppressUnityCallsForTesting)
                return true;
            return ReadContractSystemReadyCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadContractSystemReadyCore()
        {
            return ContractSystem.Instance == null || ContractSystem.loaded;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadLoadedContractLists(out List<Contract> current, out List<Contract> finished)
        {
            current = null;
            finished = null;
            if (ContractSystem.Instance == null || !ContractSystem.loaded)
                return false;
            current = ContractSystem.Instance.Contracts;
            finished = ContractSystem.Instance.ContractsFinished;
            return current != null;
        }

        private static List<LiveContractEntry> BuildLiveContractEntries(List<Contract> contracts)
        {
            var entries = new List<LiveContractEntry>();
            if (contracts == null)
                return entries;
            for (int i = 0; i < contracts.Count; i++)
            {
                Contract c = contracts[i];
                if (c == null) continue;
                entries.Add(new LiveContractEntry
                {
                    Id = c.ContractGuid,
                    State = c.ContractState,
                    DateAccepted = c.DateAccepted,
                });
            }
            return entries;
        }

        /// <summary>
        /// The live outcome mirror (design 3.15 step 5, prevention): closes every Active stock
        /// contract the committed timeline already ended at or before <paramref name="clockUT"/>
        /// (<see cref="PlanCommittedContractOutcomeClosures"/>) through the full patch's own
        /// silent path: <see cref="PlanRetiredActiveContractMoves"/> decides the finished state,
        /// <see cref="RemoveContractsByKey"/> unregisters it and takes it off the active list,
        /// <see cref="ArchiveRetiredActiveContracts"/> files it into the finished list by
        /// reflection (<see cref="TryRetireContractSilently"/>). No <c>SetState</c>, so stock pays
        /// no reward, charges no penalty, posts no message and fires no contract event; the
        /// ledger already holds the outcome and the next patch that is not deferred writes the
        /// pools. Returns the count taken off the active list.
        /// </summary>
        internal static int MirrorCommittedContractOutcomes(
            IReadOnlyList<CommittedContractOutcome> outcomes, double clockUT)
        {
            if (outcomes == null || outcomes.Count == 0)
                return 0;
            if (SuppressUnityCallsForTesting)
            {
                VerboseStablePatchState("mirror-skip|outcomes|test", "suppressed",
                    "MirrorCommittedContractOutcomes: Unity calls suppressed for testing - skipping");
                return 0;
            }
            List<Contract> current;
            List<Contract> finished;
            if (!TryReadLoadedContractLists(out current, out finished))
            {
                VerboseStablePatchState("mirror-skip|outcomes|system", "not-loaded",
                    "MirrorCommittedContractOutcomes: stock's contract list is not loaded in this scene - skipping " +
                    "(the next pass with it loaded closes them)");
                return 0;
            }

            int removed = CloseCommittedContractOutcomes(current, finished, outcomes, clockUT);
            if (removed > 0)
            {
                try
                {
                    GameEvents.Contract.onContractsLoaded.Fire();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag,
                        $"MirrorCommittedContractOutcomes: onContractsLoaded.Fire() threw: {ex.Message}");
                }
            }
            return removed;
        }

        /// <summary>
        /// The list half of <see cref="MirrorCommittedContractOutcomes"/>, over stock's two
        /// contract lists: plans the closures, takes each planned Active contract off
        /// <paramref name="current"/> (unregistered first) and files it into
        /// <paramref name="finished"/> silently, then logs one Info line. Fires no event.
        /// Returns the count taken off the active list.
        /// </summary>
        internal static int CloseCommittedContractOutcomes(
            List<Contract> current, List<Contract> finished,
            IReadOnlyList<CommittedContractOutcome> outcomes, double clockUT)
        {
            ContractOutcomeClosurePlan plan = PlanCommittedContractOutcomeClosures(
                BuildLiveContractEntries(current), outcomes, clockUT);
            int outcomeCount = outcomes != null ? outcomes.Count : 0;
            if (plan.ToRemove.Count == 0)
            {
                VerboseStablePatchState("mirror-noop|outcomes",
                    outcomeCount.ToString(IC) + "|" + plan.EarlierLifecycle.ToString(IC) + "|"
                    + plan.OutcomeLater.ToString(IC),
                    $"MirrorCommittedContractOutcomes: no Active contract to close (committedOutcomes=" +
                    $"{outcomeCount.ToString(IC)}, earlierLifecycle={plan.EarlierLifecycle.ToString(IC)}, " +
                    $"outcomeLater={plan.OutcomeLater.ToString(IC)}, clock={clockUT.ToString("R", IC)})");
                return 0;
            }

            Dictionary<Guid, RetiredContractMove> moves = PlanRetiredActiveContractMoves(
                BuildContractFilterEntries(current), plan.ToRemove, plan.TerminalIds, plan.OutcomeById,
                plan.UtById, BuildContractFilterEntries(finished), null, clockUT,
                out int alreadyFinished, out int noFinishedState, out int outcomeLater, out int noClock);

            int unregisterFailures = 0;
            var removedContracts = new List<Contract>();
            int removed = RemoveContractsByKey(current, plan.ToRemove, unregisterBeforeRemove: true,
                ref unregisterFailures, removedContracts);
            int archived = 0;
            int archiveFailed = 0;
            ArchiveRetiredActiveContracts(removedContracts, moves, finished, ref archived, ref archiveFailed,
                "MirrorCommittedContractOutcomes");

            ParsekLog.Info(Tag,
                $"MirrorCommittedContractOutcomes: closed {removed.ToString(IC)} Active contract(s) the committed " +
                $"timeline already ended at or before clock={clockUT.ToString("R", IC)} while the KSP patch is " +
                $"deferred (archived={archived.ToString(IC)}, archiveFailed={archiveFailed.ToString(IC)}, " +
                $"alreadyFinished={alreadyFinished.ToString(IC)}, noFinishedState={noFinishedState.ToString(IC)}, " +
                $"outcomeLater={outcomeLater.ToString(IC)}, noClock={noClock.ToString(IC)}, " +
                $"earlierLifecycle={plan.EarlierLifecycle.ToString(IC)}, " +
                $"unregisterFailures={unregisterFailures.ToString(IC)}) - no reward, penalty or message");
            return removed;
        }
    }
}
