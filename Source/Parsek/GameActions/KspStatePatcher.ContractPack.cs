using System;
using System.Collections.Generic;
using Contracts;

namespace Parsek
{
    // Contract packs (Contract Configurator): settling the pack's own lists after a contract
    // patch, and the committed timeline its offers are judged against (todo STRATEGIA-SUPPORT).
    internal static partial class KspStatePatcher
    {
        /// <summary>
        /// Contract Configurator's half of the patch (todo STRATEGIA-SUPPORT): the offered copies
        /// of contracts the walk holds accepted or ended leave its own offer list, it counts
        /// completed contracts again, and offers a committed future accept leaves no place for are
        /// withdrawn, with a real clock only (<see cref="ContractPackLive"/>). Nothing without the mod.
        /// </summary>
        internal static void SettleContractPack(HashSet<Guid> acceptedIds, HashSet<Guid> endedIds, double clockUT)
        {
            ContractPackLive pack = ContractPackLive.Instance;
            if (pack == null)
                return;
            try
            {
                var settled = new HashSet<Guid>(acceptedIds);
                settled.UnionWith(endedIds);
                int removed = pack.RemoveOfferedCopies(settled);
                pack.RecountCompleted();
                // This patch put back what was waiting.
                packHeldGuids = null;
                int withdrawn = IsRealClock(clockUT) ? pack.WithdrawRefusedOffers(ReadPackTimeline(clockUT)) : 0;
                ParsekLog.VerboseRateLimited(ContractPackRule.Tag, "settled",
                    $"PatchContracts: contract pack settled, offersWithdrawn={withdrawn.ToString(IC)}, " +
                    $"offeredCopiesRemoved={removed.ToString(IC)} of {settled.Count.ToString(IC)} accepted or ended contract(s)");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ContractPackRule.Tag, $"PatchContracts: settling the contract pack threw: {ex.Message}");
            }
        }

        /// <summary>
        /// The committed timeline a pack's offers are judged against at <paramref name="nowUT"/>,
        /// or null when it has no accept the game does not show. Such accepts
        /// lie ahead of the clock or, while the contract patch waits (a flight records), behind it
        /// with a contract the patch has still to put back: CC accepts some contracts on its own
        /// in flight too.
        /// </summary>
        internal static ContractPackLive.PackTimeline ReadPackTimeline(double nowUT)
        {
            CommittedFutureIndex index = CommittedFutureIndexCache.Current;
            List<ContractPackRule.Holder> all = CommittedPackAccepts(index, GameStateStore.GetContractSnapshot);
            if (all.Count == 0)
                return null;
            HashSet<string> held = LedgerOrchestrator.IsKspPatchWaiting ? HeldContractGuids() : null;
            List<ContractPackRule.Holder> missing = ContractPackRule.SelectNotInTheGame(all, nowUT, held);
            if (missing.Count == 0)
                return null;
            return new ContractPackLive.PackTimeline
            {
                NowUT = nowUT,
                NotInTheGame = missing,
                EndOf = c => PackContractEnd(index, c.ContractGuid.ToString(), nowUT,
                    c.ContractState == Contract.State.Active
                        ? ContractSlotReservation.SlotReleaseUT(c.DateAccepted, c.DateDeadline)
                        : ContractSlotReservation.NewAcceptReleaseUT(c, nowUT)),
                EndByDeadline = deadlineUT => ContractSlotReservation.SlotReleaseUT(nowUT, deadlineUT)
            };
        }

        private static CommittedFutureIndex packAcceptsOf;
        private static List<ContractPackRule.Holder> packAccepts;

        /// <summary>
        /// Every pack contract the committed timeline accepts, from its accept snapshot, each
        /// accept with the row that ends it. Read once per index instance: CC judges many
        /// contracts per frame, and a career with no committed pack contract costs a list check.
        /// </summary>
        internal static List<ContractPackRule.Holder> CommittedPackAccepts(CommittedFutureIndex index,
            Func<string, ConfigNode> snapshotOf)
        {
            if (index == null)
                return new List<ContractPackRule.Holder>();
            if (ReferenceEquals(packAcceptsOf, index) && packAccepts != null)
                return packAccepts;
            var result = new List<ContractPackRule.Holder>();
            foreach (CommittedFutureEntry e in index.FutureEntriesOfKind(
                CommittedFutureKind.ContractAccept, double.NegativeInfinity))
            {
                ContractPackRule.Holder h = ContractPackRule.FromSnapshot(e.Key, snapshotOf(e.Key));
                if (h == null)
                    continue;
                h.StartUT = e.UT;
                h.EndUT = PackContractEnd(index, e.Key, e.UT, ContractSlotReservation.SlotReleaseUT(e.UT, e.DeadlineUT));
                h.EndsCompleted = index.FirstFuture(CommittedFutureKind.ContractComplete, e.Key, e.UT)?.UT == h.EndUT;
                h.Title = e.Title ?? h.Title;
                result.Add(h);
            }
            packAccepts = result;
            packAcceptsOf = index;
            return result;
        }

        /// <summary>When the committed timeline ends a contract open at <paramref name="ut"/>, at
        /// the latest at its deadline <paramref name="deadlineUT"/> (+infinity for none).</summary>
        private static double PackContractEnd(CommittedFutureIndex index, string guid, double ut, double deadlineUT)
        {
            Func<CommittedFutureKind, double> first =
                kind => index.FirstFuture(kind, guid, ut)?.UT ?? double.PositiveInfinity;
            return Math.Min(Math.Min(deadlineUT, first(CommittedFutureKind.ContractComplete)),
                Math.Min(first(CommittedFutureKind.ContractFail), first(CommittedFutureKind.ContractCancel)));
        }

        private static HashSet<string> packHeldGuids;
        private static ContractSystem packLiveSystem;
        private static int packLiveCurrent = -1;
        private static int packLiveFinished = -1;

        /// <summary>The guids of every contract stock's lists have held since the last contract
        /// patch or load. One that left both lists meanwhile (stock files a contract whose
        /// requirements no longer hold in neither) had its place and is not waiting for the
        /// patch. The lists are read again when either one grows or shrinks.</summary>
        private static HashSet<string> HeldContractGuids()
        {
            ContractSystem system = ContractSystem.Instance;
            List<Contract> current = system != null ? system.Contracts : null;
            List<Contract> finished = system != null ? system.ContractsFinished : null;
            int currentCount = current != null ? current.Count : 0;
            int finishedCount = finished != null ? finished.Count : 0;
            if (packHeldGuids == null || !ReferenceEquals(system, packLiveSystem))
                packHeldGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            else if (currentCount == packLiveCurrent && finishedCount == packLiveFinished)
                return packHeldGuids;
            HashSet<string> guids = packHeldGuids;
            for (int i = 0; i < currentCount; i++)
                if (current[i] != null)
                    guids.Add(current[i].ContractGuid.ToString());
            for (int i = 0; i < finishedCount; i++)
                if (finished[i] != null)
                    guids.Add(finished[i].ContractGuid.ToString());
            packLiveSystem = system;
            packLiveCurrent = currentCount;
            packLiveFinished = finishedCount;
            return guids;
        }

        /// <summary>Another save's timeline and contracts are read afresh.</summary>
        internal static void ResetPackCaches()
        {
            packAcceptsOf = null;
            packAccepts = null;
            packHeldGuids = null;
            packLiveSystem = null;
            packLiveCurrent = -1;
            packLiveFinished = -1;
        }
    }
}
