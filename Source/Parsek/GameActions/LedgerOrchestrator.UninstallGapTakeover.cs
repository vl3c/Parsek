using System;
using System.Collections.Generic;
using System.Globalization;
using Contracts;

namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        // ================================================================
        // Uninstall gap takeover (docs/dev/design-uninstall-gap-takeover.md section 2)
        // ================================================================

        /// <summary>Test seams for the takeover's live reads; null in production. Cleared by ResetForTesting.</summary>
        internal static Func<List<UninstallGapTakeover.FinishedContract>> GapFinishedContractsForTesting;
        internal static Func<List<UninstallGapTakeover.AcceptedContract>> GapAcceptedContractsForTesting;
        internal static Func<string, bool> GapContractTypeRegisteredForTesting;
        internal static Func<HashSet<string>> GapResearchedTechForTesting;
        internal static Func<Dictionary<string, int>> GapFacilityLevelsForTesting;
        internal static Func<List<StockBuildingProbe>> GapBuildingsForTesting;
        internal static Func<List<UninstallGapTakeover.LiveStrategy>> GapStrategiesForTesting;
        internal static Func<List<UninstallGapTakeover.LiveKerbal>> GapRosterForTesting;
        internal static Func<double> GapLiveReputationForTesting;

        internal static void ResetUninstallGapSeamsForTesting()
        {
            GapFinishedContractsForTesting = null;
            GapAcceptedContractsForTesting = null;
            GapContractTypeRegisteredForTesting = null;
            GapResearchedTechForTesting = null;
            GapFacilityLevelsForTesting = null;
            GapBuildingsForTesting = null;
            GapStrategiesForTesting = null;
            GapRosterForTesting = null;
            GapLiveReputationForTesting = null;
        }

        /// <summary>
        /// Runs the open uninstall gap takeover: every category still open whose stock state is
        /// ready is read, its rows filed at the reinstall moment (stock-applied, tagged with the
        /// takeover id) and the category marked captured. Runs at the top of every
        /// recalculation (<see cref="PrepareRecalculationWalk"/>), from the contract patch once
        /// stock's contracts are loaded and from stock's strategy load. A category that is not
        /// ready defers (one Verbose line per change); while it does, its stock patch is
        /// skipped (<see cref="UninstallGapTakeover.SkipPatchWhilePending"/>). The pools are
        /// captured by their first measured patch (<c>KspStatePatcher.MeasureStockPool</c>).
        /// </summary>
        /// <returns>The number of rows filed by this call.</returns>
        internal static int EnsureUninstallGapTakeover(bool stockContractsLoaded)
        {
            GapTakeoverRecord gap = Ledger.OpenGapTakeover;
            if (gap == null)
                return 0;
            if (Ledger.IsHeldUnreadable)
            {
                DeferGap(gap, "all", "the ledger is held unreadable");
                return 0;
            }

            int filed = 0;
            // [ERS-exempt] the whole ledger, any state: a row anywhere on the timeline names its identity.
            IReadOnlyList<GameAction> ledgerActions = Ledger.Actions;
            IReadOnlyList<GameAction> effective = null;
            Func<IReadOnlyList<GameAction>> els = () => effective ?? (effective = EffectiveState.ComputeELS());

            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Contracts))
                filed += TakeOverGapContracts(gap, stockContractsLoaded, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Tech))
                filed += TakeOverGapTech(gap, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Facilities))
                filed += TakeOverGapFacilities(gap, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Milestones))
                filed += TakeOverGapMilestones(gap, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Subjects))
                filed += TakeOverGapSubjects(gap, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Strategies))
                filed += TakeOverGapStrategies(gap, ledgerActions, els);
            if (!gap.IsCategoryCaptured(GapTakeoverRecord.Kerbals))
                filed += TakeOverGapKerbals(gap, ledgerActions, els);

            if (filed > 0)
                LedgerTimelineSignal.OnTimelineDataChanged?.Invoke();
            UninstallGapTakeover.LogCompleteIfDone(gap);
            return filed;
        }

        private static void DeferGap(GapTakeoverRecord gap, string category, string reason)
        {
            ParsekLog.VerboseOnChange(UninstallGapTakeover.Tag, "defer|" + category, reason,
                "deferring " + category + ": " + reason + " (takeover " + gap.Id + ")");
        }

        private static int FileGapRows(GapTakeoverRecord gap, string category, List<GameAction> rows,
            UninstallGapTakeover.SelectStats stats, Func<GameAction, string> describe)
        {
            if (rows.Count > 0)
                Ledger.AddActions(rows, LedgerRowWriter.StockApplied);
            gap.MarkCaptured(category, rows.Count);
            var sample = new List<string>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
                sample.Add(describe(rows[i]));
            ParsekLog.Info(UninstallGapTakeover.Tag,
                "took over " + category + " for " + gap.Id + " at ut="
                + gap.ResumeUT.ToString("R", CultureInfo.InvariantCulture) + ": "
                + UninstallGapTakeover.FormatStats(stats)
                + (sample.Count > 0 ? " ids=[" + KspStatePatcher.ComposeBoundedIdentitySample(sample, 10) + "]" : ""));
            LogGapDuplicates(gap, category, stats);
            return rows.Count;
        }

        /// <summary>
        /// The duplicate lines of one category's takeover: one Info line counting the results
        /// the gap repeated whose timeline version counts (owner ruling 8), and one counting
        /// those whose gap state is kept now because the timeline's row is dated after the
        /// reinstall (owner ruling 9), with a bounded id sample.
        /// </summary>
        internal static void LogGapDuplicates(GapTakeoverRecord gap, string category,
            UninstallGapTakeover.SelectStats stats)
        {
            int keptNow = stats.KeptNow;
            int timelineCounts = Math.Max(0, stats.Duplicates - keptNow);
            if (timelineCounts > 0)
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    category + ": " + timelineCounts.ToString(CultureInfo.InvariantCulture)
                    + " result(s) the gap repeated that a committed row dated after the last Parsek save also has"
                    + " (owner ruling 8): the timeline's version counts, the gap's copy is not taken over"
                    + (IsGapCostCategory(category) ? " and what stock charged for it stays spent" : ""));
            if (keptNow > 0)
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    category + ": kept the gap's result now for " + keptNow.ToString(CultureInfo.InvariantCulture)
                    + " result(s) a committed row dated after the reinstall also has (owner ruling 9): taken over at ut="
                    + gap.ResumeUT.ToString("R", CultureInfo.InvariantCulture)
                    + ", the timeline's later row costs nothing and changes nothing ids=["
                    + KspStatePatcher.ComposeBoundedIdentitySample(stats.KeptNowIds, 10) + "]");
        }

        private static bool IsGapCostCategory(string category)
        {
            return category == GapTakeoverRecord.Tech || category == GapTakeoverRecord.Facilities
                || category == GapTakeoverRecord.Strategies || category == GapTakeoverRecord.Kerbals;
        }

        /// <summary>
        /// Owner ruling 8: files the rows that remove, at the reinstall, the rewards stock paid
        /// in the gap for results a committed row dated after the last Parsek save also pays.
        /// Parsek-authored, so the stock pool reference never steps them as a stock payment:
        /// they reach the pools through the write. One Info line with the amounts.
        /// </summary>
        private static int FileGapDuplicateRemovals(GapTakeoverRecord gap, string category,
            List<UninstallGapTakeover.DuplicateReward> rewards)
        {
            if (rewards == null || rewards.Count == 0)
                return 0;
            List<GameAction> rows = UninstallGapTakeover.BuildDuplicateRemovalRows(
                gap, rewards, GapReputationCurveAt(ReadGapLiveReputation()));
            if (rows.Count > 0)
                Ledger.AddActions(rows, LedgerRowWriter.ParsekAuthored);
            var sample = new List<string>(rewards.Count);
            for (int i = 0; i < rewards.Count; i++)
                sample.Add(UninstallGapTakeover.FormatDuplicateReward(rewards[i]));
            var amounts = new List<string>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
                amounts.Add(rows[i].AdjustmentPool + "=" + rows[i].AdjustmentAmount.ToString("R", CultureInfo.InvariantCulture));
            ParsekLog.Info(UninstallGapTakeover.Tag,
                category + ": removed the reward stock paid in the gap for " + rewards.Count.ToString(CultureInfo.InvariantCulture)
                + " result(s) the timeline pays (owner ruling 8) at ut="
                + gap.ResumeUT.ToString("R", CultureInfo.InvariantCulture)
                + " [" + string.Join(" ", amounts.ToArray()) + "] ids=["
                + KspStatePatcher.ComposeBoundedIdentitySample(sample, 10) + "]");
            return rows.Count;
        }

        /// <summary>
        /// Stock's reputation curve for a gap reward of nominal size, read at the live
        /// reputation less that reward (the reputation stock applied it at); null when the live
        /// reputation is unknown (the removal stays nominal).
        /// </summary>
        internal static Func<double, double> GapReputationCurveAt(double liveReputation)
        {
            if (double.IsNaN(liveReputation) || double.IsInfinity(liveReputation))
                return null;
            return nominal => ReputationModule.ApplyReputationCurve(
                (float)nominal, (float)(liveReputation - nominal)).actualDelta;
        }

        /// <summary>Stock's live reputation, NaN when it cannot be read (removal stays nominal).</summary>
        private static double ReadGapLiveReputation()
        {
            var seam = GapLiveReputationForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadGapLiveReputationCore();
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadGapLiveReputationCore()
        {
            var rep = global::Reputation.Instance;
            return rep != null ? rep.reputation : double.NaN;
        }

        // ---------------- contracts ----------------

        private static int TakeOverGapContracts(GapTakeoverRecord gap, bool stockContractsLoaded,
            IReadOnlyList<GameAction> ledgerActions, Func<IReadOnlyList<GameAction>> els)
        {
            if (!Ledger.ContractAdoption.Captured)
            {
                DeferGap(gap, GapTakeoverRecord.Contracts, "the install-time contract adoption has not run");
                return 0;
            }
            ContractAdoptionProbe probe = ReadContractAdoptionProbe();
            bool loaded = probe.ContractsLoaded || (probe.ContractSystemPresent && stockContractsLoaded);
            if (!probe.ContractSystemPresent || !loaded || probe.Contracts == null)
            {
                DeferGap(gap, GapTakeoverRecord.Contracts, "stock's contracts are not loaded");
                return 0;
            }
            List<UninstallGapTakeover.FinishedContract> finished = ReadGapFinishedContracts();
            if (finished == null)
            {
                DeferGap(gap, GapTakeoverRecord.Contracts, "stock's finished contracts are unreadable");
                return 0;
            }

            // Accepted in the gap: the install adoption's own selection, dated at the reinstall.
            PreLedgerContractAdoption.AdoptionStats adoptStats;
            List<PreLedgerContractAdoption.Adoption> adoptions = SelectContractAdoptions(
                probe.Contracts, ledgerActions, CollectCapturedGameStateEvents(), gap.ResumeUT, out adoptStats);
            var rows = new List<GameAction>();
            for (int i = 0; i < adoptions.Count; i++)
            {
                GameAction row = adoptions[i].Row;
                row.TakeoverId = gap.Id;
                rows.Add(row);
                if (adoptions[i].Snapshot != null)
                    GameStateStore.AddContractSnapshot(row.ContractId, adoptions[i].Snapshot, gap.ResumeUT);
            }

            var currentIds = new List<string>(probe.Contracts.Count);
            var activeIds = new List<string>();
            for (int i = 0; i < probe.Contracts.Count; i++)
            {
                currentIds.Add(probe.Contracts[i].Guid);
                if (probe.Contracts[i].IsActive)
                    activeIds.Add(probe.Contracts[i].Guid);
            }
            UninstallGapTakeover.SelectStats stats;
            rows.AddRange(UninstallGapTakeover.SelectContractOutcomes(
                gap, els(), currentIds, finished, IsGapContractTypeRegistered, out stats));
            stats.Observed += probe.Contracts.Count;
            stats.Filed += adoptions.Count;
            stats.Duplicates += UninstallGapTakeover.CountContractDuplicates(gap, ledgerActions, activeIds);
            int filed = FileGapRows(gap, GapTakeoverRecord.Contracts, rows, stats,
                r => r.Type + ":" + (string.IsNullOrEmpty(r.ContractTitle) ? r.ContractId : r.ContractTitle));
            List<UninstallGapTakeover.DuplicateReward> removals =
                UninstallGapTakeover.SelectContractDuplicateRewards(gap, els(), finished);
            // The advance and parameter rewards of a gap accept the timeline also pays (todo
            // GAP-DUP-CONTRACT-ADVANCE). An unreadable list files none and holds nothing back.
            List<UninstallGapTakeover.AcceptedContract> accepted = ReadGapAcceptedContracts();
            if (accepted != null)
                removals.AddRange(UninstallGapTakeover.SelectContractAcceptDuplicateRewards(
                    gap, els(), accepted, currentIds));
            return filed + FileGapDuplicateRemovals(gap, GapTakeoverRecord.Contracts, removals);
        }

        private static List<UninstallGapTakeover.AcceptedContract> ReadGapAcceptedContracts()
        {
            var seam = GapAcceptedContractsForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadGapAcceptedContractsLive();
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(UninstallGapTakeover.Tag,
                    "could not read stock's accepted contracts (" + ex.GetType().Name
                    + "); no advance or parameter reward of a gap accept is removed");
                return null;
            }
        }

        /// <summary>
        /// Stock's accepted contracts at the reinstall: the Active ones and the finished ones
        /// whose state means they were accepted (Completed, Failed, DeadlineExpired, Cancelled),
        /// with each one's advance, accept date and Complete parameters.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<UninstallGapTakeover.AcceptedContract> ReadGapAcceptedContractsLive()
        {
            var system = ContractSystem.Instance;
            if (system == null)
                return null;
            var result = new List<UninstallGapTakeover.AcceptedContract>();
            AddGapAcceptedContracts(system.Contracts, result);
            AddGapAcceptedContracts(system.ContractsFinished, result);
            return result;
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void AddGapAcceptedContracts(List<Contract> contracts,
            List<UninstallGapTakeover.AcceptedContract> result)
        {
            if (contracts == null)
                return;
            for (int i = 0; i < contracts.Count; i++)
            {
                Contract c = contracts[i];
                if (c == null)
                    continue;
                switch (c.ContractState)
                {
                    case Contract.State.Active:
                    case Contract.State.Completed:
                    case Contract.State.Failed:
                    case Contract.State.DeadlineExpired:
                    case Contract.State.Cancelled:
                        break;
                    default:
                        continue;
                }
                var parameterIds = new List<string>();
                AddCompletedParameterIndexPaths(c, new List<int>(), parameterIds, 0);
                result.Add(new UninstallGapTakeover.AcceptedContract
                {
                    Guid = c.ContractGuid.ToString(),
                    DateAccepted = c.DateAccepted,
                    FundsAdvance = c.FundsAdvance,
                    CompletedParameterIds = parameterIds,
                });
            }
        }

        /// <summary>
        /// The index paths (the ledger's <c>ContractParameterId</c> form,
        /// <see cref="GameStateRecorder.BuildContractParameterIndexPath"/>) of every Complete
        /// parameter under <paramref name="host"/>, walked root first from the contract.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void AddCompletedParameterIndexPaths(
            IContractParameterHost host, List<int> pathRootFirst, List<string> into, int depth)
        {
            if (host == null || depth > 32)
                return;
            int count = host.ParameterCount;
            for (int i = 0; i < count; i++)
            {
                ContractParameter p = host.GetParameter(i);
                if (p == null)
                    continue;
                pathRootFirst.Add(i);
                if (p.State == ParameterState.Complete)
                    into.Add(GameStateRecorder.BuildContractParameterIndexPath(pathRootFirst));
                AddCompletedParameterIndexPaths(p, pathRootFirst, into, depth + 1);
                pathRootFirst.RemoveAt(pathRootFirst.Count - 1);
            }
        }

        private static List<UninstallGapTakeover.FinishedContract> ReadGapFinishedContracts()
        {
            var seam = GapFinishedContractsForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadGapFinishedContractsLive();
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(UninstallGapTakeover.Tag,
                    "could not read stock's finished contracts (" + ex.GetType().Name + ")");
                return null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<UninstallGapTakeover.FinishedContract> ReadGapFinishedContractsLive()
        {
            var system = ContractSystem.Instance;
            if (system == null)
                return null;
            var result = new List<UninstallGapTakeover.FinishedContract>();
            List<Contract> finished = system.ContractsFinished;
            if (finished == null)
                return result;
            for (int i = 0; i < finished.Count; i++)
            {
                Contract c = finished[i];
                if (c == null)
                    continue;
                UninstallGapTakeover.FinishedState state;
                switch (c.ContractState)
                {
                    case Contract.State.Completed: state = UninstallGapTakeover.FinishedState.Completed; break;
                    case Contract.State.Failed: state = UninstallGapTakeover.FinishedState.Failed; break;
                    case Contract.State.DeadlineExpired: state = UninstallGapTakeover.FinishedState.DeadlineExpired; break;
                    case Contract.State.Cancelled: state = UninstallGapTakeover.FinishedState.Cancelled; break;
                    default: continue;
                }
                result.Add(new UninstallGapTakeover.FinishedContract
                {
                    Guid = c.ContractGuid.ToString(),
                    State = state,
                    DateFinished = c.DateFinished,
                    FundsCompletion = c.FundsCompletion,
                    ScienceCompletion = c.ScienceCompletion,
                    ReputationCompletion = c.ReputationCompletion,
                });
            }
            return result;
        }

        private static bool IsGapContractTypeRegistered(string typeName)
        {
            var seam = GapContractTypeRegisteredForTesting;
            if (seam != null)
                return seam(typeName);
            if (string.IsNullOrEmpty(typeName))
                return true;
            try
            {
                return IsContractTypeRegisteredLive(typeName);
            }
            catch (Exception)
            {
                return true;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsContractTypeRegisteredLive(string typeName)
        {
            return ContractSystem.GetContractType(typeName) != null;
        }

        // ---------------- tech ----------------

        private static int TakeOverGapTech(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            HashSet<string> researched = ReadGapResearchedTech();
            if (researched == null)
            {
                DeferGap(gap, GapTakeoverRecord.Tech, "R&D's tech tree is not loaded");
                return 0;
            }
            HashSet<string> target = KspStatePatcher.BuildTargetTechIdsForPatch(
                GameStateStore.Baselines, els(), gap.ResumeUT);
            if (target == null)
            {
                // No tech baseline: the tech patch has no target and never re-locks a node, so
                // there is nothing to take over (and no pre-gap set to tell gap nodes from).
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    "tech: no tech baseline at the reinstall, the tech patch writes nothing; nothing to take over");
                return FileGapRows(gap, GapTakeoverRecord.Tech, new List<GameAction>(),
                    default(UninstallGapTakeover.SelectStats), r => r.NodeId);
            }
            UninstallGapTakeover.SelectStats stats;
            List<GameAction> rows = UninstallGapTakeover.SelectTech(gap, researched, target, ledgerActions, out stats, els());
            return FileGapRows(gap, GapTakeoverRecord.Tech, rows, stats, r => r.NodeId);
        }

        private static HashSet<string> ReadGapResearchedTech()
        {
            var seam = GapResearchedTechForTesting;
            if (seam != null)
                return seam();
            SubjectSeedProbe rnd = ReadSubjectSeedProbe();
            if (!rnd.RndPresent || !rnd.RndLoaded)
                return null;
            try
            {
                return ReadGapResearchedTechLive();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static HashSet<string> ReadGapResearchedTechLive()
        {
            Dictionary<string, ProtoTechNode> nodes = KspStatePatcher.GetProtoTechNodesDictionary();
            if (nodes == null)
                return null;
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in nodes)
                if (kv.Value != null && kv.Value.state == RDTech.State.Available)
                    result.Add(kv.Key);
            return result;
        }

        // ---------------- facilities ----------------

        private static int TakeOverGapFacilities(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            string deferral;
            Dictionary<string, int> live = ReadGapFacilityLevels(out deferral);
            if (live == null)
            {
                DeferGap(gap, GapTakeoverRecord.Facilities,
                    "stock's facility levels are not loaded (" + (deferral ?? "unreadable") + ")");
                return 0;
            }
            // Stock's building states are needed only for a building the ledger has a row for.
            Dictionary<string, GameAction> buildingRows =
                UninstallGapTakeover.LedgerBuildingRowsAtResume(gap,
                    FacilityStatePatcher.LastBuildingRows(els(), double.NegativeInfinity, gap.ResumeUT, null));
            Dictionary<string, bool> stockDestroyed = null;
            if (buildingRows.Count > 0)
            {
                stockDestroyed = ReadGapDestroyedBuildings(out deferral);
                if (stockDestroyed == null)
                {
                    DeferGap(gap, GapTakeoverRecord.Facilities,
                        "stock's building states are not loaded (" + (deferral ?? "unreadable") + ")");
                    return 0;
                }
            }
            int ledgerPaidFallbacks;
            Dictionary<string, int> installLevels = FacilitiesModule.ResolveInstallLevels(
                GameStateStore.Baselines, ledgerActions, out ledgerPaidFallbacks);
            var below = new List<string>();
            UninstallGapTakeover.SelectStats stats;
            List<GameAction> rows = UninstallGapTakeover.SelectFacilities(
                gap, live, els(), ledgerActions,
                id =>
                {
                    bool fromInstall;
                    return FacilityStatePatcher.ResolveDefaultFacilityLevel(id, installLevels, out fromInstall);
                },
                below, out stats);
            for (int i = 0; i < below.Count; i++)
                ParsekLog.Warn(UninstallGapTakeover.Tag,
                    "facility below the ledger's level at the reinstall (" + below[i]
                    + "): stock has no downgrade to take over, nothing filed");
            rows.AddRange(UninstallGapTakeover.SelectBuildings(
                gap, stockDestroyed, buildingRows, els(), ref stats));
            return FileGapRows(gap, GapTakeoverRecord.Facilities, rows, stats,
                r => r.FacilityId + "->"
                    + (r.Type == GameActionType.FacilityRepair ? "repaired"
                        : r.Type == GameActionType.FacilityDestruction ? "destroyed"
                        : r.ToLevel.ToString(CultureInfo.InvariantCulture)));
        }

        private static Dictionary<string, bool> ReadGapDestroyedBuildings(out string deferral)
        {
            List<StockBuildingProbe> probes;
            var seam = GapBuildingsForTesting;
            try
            {
                probes = seam != null ? seam() : StockBuildingStates.ReadLive();
            }
            catch (Exception ex)
            {
                deferral = "reading stock's buildings threw " + ex.GetType().Name;
                return null;
            }
            return StockBuildingStates.ResolveDestroyed(probes, out deferral);
        }

        private static Dictionary<string, int> ReadGapFacilityLevels(out string deferral)
        {
            deferral = null;
            var seam = GapFacilityLevelsForTesting;
            if (seam != null)
            {
                Dictionary<string, int> seamed = seam();
                if (seamed == null)
                    deferral = "test seam: not loaded";
                return seamed;
            }
            List<StockFacilityProbe> probes;
            try
            {
                probes = StockFacilityLevels.ReadLive();
            }
            catch (Exception ex)
            {
                deferral = "reading stock's facilities threw " + ex.GetType().Name;
                return null;
            }
            int fromSave;
            Dictionary<string, int> levels = StockFacilityLevels.ResolveLedgerLevels(probes, out fromSave, out deferral);
            if (levels != null && fromSave > 0)
                ParsekLog.Verbose(UninstallGapTakeover.Tag,
                    "facilities: read " + levels.Count.ToString(CultureInfo.InvariantCulture)
                    + " level(s), " + fromSave.ToString(CultureInfo.InvariantCulture)
                    + " from the save's facility node (no building registered yet)");
            return levels;
        }

        // ---------------- milestones ----------------

        private static int TakeOverGapMilestones(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            if (!Ledger.ProgressSeed.Captured)
            {
                DeferGap(gap, GapTakeoverRecord.Milestones, "the pre-ledger progress seed has not been captured");
                return 0;
            }
            ProgressSeedProbe probe = ReadProgressSeedProbe();
            string deferral = PreLedgerProgressSeed.DescribeCaptureDeferral(
                probe.TrackerPresent, probe.TrackerLoaded, probe.Nodes != null);
            if (deferral != null)
            {
                DeferGap(gap, GapTakeoverRecord.Milestones, deferral);
                return 0;
            }
            PreLedgerProgressSeed.CaptureStats captureStats;
            PreLedgerProgressSeed now = PreLedgerProgressSeed.Capture(
                probe.Nodes, ledgerActions, GameStateStore.Events, out captureStats);
            UninstallGapTakeover.SelectStats stats;
            var liveComplete = new List<string>();
            for (int i = 0; i < probe.Nodes.Count; i++)
                if (probe.Nodes[i].IsComplete)
                    liveComplete.Add(probe.Nodes[i].QualifiedId);
            PreLedgerProgressSeed seed = Ledger.ProgressSeed;
            List<GameAction> rows = UninstallGapTakeover.SelectMilestones(
                gap, now.OneShotIds, seed.Captured ? seed.OneShotIds : null, liveComplete, ledgerActions, out stats);
            int filed = FileGapRows(gap, GapTakeoverRecord.Milestones, rows, stats, r => r.MilestoneId);
            return filed + FileGapDuplicateRemovals(gap, GapTakeoverRecord.Milestones,
                UninstallGapTakeover.SelectMilestoneDuplicateRewards(
                    gap, els(), liveComplete, seed.Captured ? seed.OneShotIds : null));
        }

        // ---------------- subjects ----------------

        private static int TakeOverGapSubjects(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            if (!Ledger.SubjectSeed.Captured)
            {
                DeferGap(gap, GapTakeoverRecord.Subjects, "the pre-ledger subject seed has not been captured");
                return 0;
            }
            SubjectSeedProbe probe = ReadSubjectSeedProbe();
            string deferral = PreLedgerSubjectSeed.DescribeCaptureDeferral(
                probe.RndPresent, probe.RndLoaded, probe.Subjects != null);
            if (deferral != null)
            {
                DeferGap(gap, GapTakeoverRecord.Subjects, deferral);
                return 0;
            }
            PreLedgerSubjectSeed.CaptureStats captureStats;
            PreLedgerSubjectSeed now = PreLedgerSubjectSeed.Capture(
                probe.Subjects, ledgerActions, GameStateRecorder.PendingScienceSubjects, out captureStats);
            UninstallGapTakeover.SelectStats stats;
            List<GameAction> rows = UninstallGapTakeover.SelectSubjects(
                gap, now, Ledger.SubjectSeed, ledgerActions, out stats);
            int filed = FileGapRows(gap, GapTakeoverRecord.Subjects, rows, stats,
                r => r.SubjectId + "+" + r.ScienceAwarded.ToString("R", CultureInfo.InvariantCulture));

            // Owner ruling 8: the gap's gain per subject counted against the rows up to the
            // last Parsek save only, so the part a later committed row also credits is known.
            var upToLastSave = new List<GameAction>(ledgerActions.Count);
            for (int i = 0; i < ledgerActions.Count; i++)
                if (ledgerActions[i] != null && ledgerActions[i].UT <= gap.LastParsekSaveUT)
                    upToLastSave.Add(ledgerActions[i]);
            PreLedgerSubjectSeed.CaptureStats beforeStats;
            PreLedgerSubjectSeed beforeGap = PreLedgerSubjectSeed.Capture(
                probe.Subjects, upToLastSave, GameStateRecorder.PendingScienceSubjects, out beforeStats);
            return filed + FileGapDuplicateRemovals(gap, GapTakeoverRecord.Subjects,
                UninstallGapTakeover.SelectSubjectDuplicateRewards(gap, beforeGap, Ledger.SubjectSeed, els()));
        }

        // ---------------- strategies ----------------

        private static int TakeOverGapStrategies(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            List<UninstallGapTakeover.LiveStrategy> stock = ReadGapStrategies();
            if (stock == null)
            {
                DeferGap(gap, GapTakeoverRecord.Strategies, "stock's strategy list is not loaded");
                return 0;
            }
            UninstallGapTakeover.SelectStats stats;
            List<GameAction> rows = UninstallGapTakeover.SelectStrategies(gap, stock, els(), ledgerActions, out stats);
            return FileGapRows(gap, GapTakeoverRecord.Strategies, rows, stats, r => r.Type + ":" + r.StrategyId);
        }

        private static List<UninstallGapTakeover.LiveStrategy> ReadGapStrategies()
        {
            var seam = GapStrategiesForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadGapStrategiesLive();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<UninstallGapTakeover.LiveStrategy> ReadGapStrategiesLive()
        {
            var system = global::Strategies.StrategySystem.Instance;
            if (system == null || system.Strategies == null || system.Strategies.Count == 0)
                return null;
            var result = new List<UninstallGapTakeover.LiveStrategy>();
            for (int i = 0; i < system.Strategies.Count; i++)
            {
                var s = system.Strategies[i];
                string id = s?.Config?.Name;
                if (string.IsNullOrEmpty(id))
                    continue;
                StrategyResource src, tgt;
                GameStateRecorder.TryExtractStrategyResourceFlow(s, out src, out tgt);
                result.Add(new UninstallGapTakeover.LiveStrategy
                {
                    Id = id, IsActive = s.IsActive, Factor = s.Factor, Source = src, Target = tgt,
                });
            }
            return result;
        }

        // ---------------- kerbals ----------------

        private static int TakeOverGapKerbals(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<IReadOnlyList<GameAction>> els)
        {
            List<UninstallGapTakeover.LiveKerbal> roster = ReadGapRoster();
            if (roster == null)
            {
                DeferGap(gap, GapTakeoverRecord.Kerbals, "the crew roster is not loaded");
                return 0;
            }
            var known = new List<string>();
            IReadOnlyList<GameStateBaseline> baselines = GameStateStore.Baselines;
            if (baselines != null)
                for (int i = 0; i < baselines.Count; i++)
                {
                    GameStateBaseline b = baselines[i];
                    if (b == null || b.ut > gap.LastParsekSaveUT || b.crewEntries == null)
                        continue;
                    for (int j = 0; j < b.crewEntries.Count; j++)
                        known.Add(b.crewEntries[j].name);
                }
            UninstallGapTakeover.SelectStats stats;
            List<GameAction> rows = UninstallGapTakeover.SelectKerbals(gap, roster, ledgerActions, known, out stats);

            // Owner ruling 8: one who died in the gap and whom a later committed flight uses
            // stays dead from the gap on; that flight only replays (its spawn is refused).
            List<string> dead = UninstallGapTakeover.SelectKerbalsDeadInGap(gap, roster,
                KerbalsModule.RowsByWhoFlew(els(), EffectiveState.ComputeERS()));
            for (int i = 0; i < dead.Count; i++)
                if (gap.AddDeadInGap(dead[i]))
                    ParsekLog.Info(UninstallGapTakeover.Tag,
                        "kerbals: " + dead[i] + " died while Parsek was uninstalled and a committed flight after"
                        + " the last Parsek save uses him (owner ruling 8): he stays dead, that flight only replays");
            return FileGapRows(gap, GapTakeoverRecord.Kerbals, rows, stats, r => r.KerbalName);
        }

        private static List<UninstallGapTakeover.LiveKerbal> ReadGapRoster()
        {
            var seam = GapRosterForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadGapRosterLive();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<UninstallGapTakeover.LiveKerbal> ReadGapRosterLive()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
                return null;
            var result = new List<UninstallGapTakeover.LiveKerbal>();
            HashSet<string> frozen = FrozenCrewReader.EverybodyFrozen();
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm == null)
                    continue;
                result.Add(new UninstallGapTakeover.LiveKerbal
                {
                    Name = pcm.name,
                    Trait = pcm.trait,
                    Gender = pcm.gender.ToString(),
                    Level = pcm.experienceLevel,
                    Courage = pcm.courage,
                    Stupidity = pcm.stupidity,
                    Veteran = pcm.veteran,
                    Badass = pcm.isBadass,
                    AvailableOrAssigned = pcm.rosterStatus == ProtoCrewMember.RosterStatus.Available
                        || pcm.rosterStatus == ProtoCrewMember.RosterStatus.Assigned,
                    DeadOrMissing = (pcm.rosterStatus == ProtoCrewMember.RosterStatus.Dead
                        || pcm.rosterStatus == ProtoCrewMember.RosterStatus.Missing) && !frozen.Contains(pcm.name),
                });
            }
            return result;
        }
    }
}
