using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The pure per-category selections of an uninstall gap takeover
    /// (docs/dev/design-uninstall-gap-takeover.md section 2): what stock holds at the reinstall
    /// against what the ledger holds at <see cref="GapTakeoverRecord.ResumeUT"/>, as rows dated
    /// at the reinstall that pay nothing (the pools' change is the pool adjustment row), except
    /// subject science. Every row carries <see cref="GameAction.TakeoverId"/>.
    ///
    /// <para>"What the ledger holds at ResumeUT" reads the effective ledger's rows at or before
    /// ResumeUT; "named by the ledger" reads every row in any state. A row dated inside the gap
    /// (after the last Parsek save, at or before the reinstall) that names what stock gained in
    /// the gap is a committed future the gap also played (open question Q2): such an identity
    /// is counted as a duplicate (one Verbose line per category) and nothing is filed for it.</para>
    /// </summary>
    internal static partial class UninstallGapTakeover
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Stock's finished contract states that file a takeover row.</summary>
        internal enum FinishedState
        {
            Completed,
            Failed,
            DeadlineExpired,
            Cancelled,
        }

        /// <summary>One entry of stock's <c>ContractsFinished</c> list.</summary>
        internal struct FinishedContract
        {
            public string Guid;
            public FinishedState State;
        }

        /// <summary>Counters of one category's selection, for its summary line.</summary>
        internal struct SelectStats
        {
            public int Observed;
            public int Filed;
            public int Duplicates;
            public int Skipped;
        }

        private static GameAction Stamp(GameAction row, GapTakeoverRecord gap)
        {
            row.UT = gap.ResumeUT;
            row.RecordingId = null;
            row.TakeoverId = gap.Id;
            return row;
        }

        /// <summary>Pure: the ids a row of <paramref name="type"/> names at or before ResumeUT,
        /// latest row deciding (<paramref name="key"/> reads the id).</summary>
        private static bool IsInsideGapWindow(GapTakeoverRecord gap, GameAction a)
        {
            return a != null && gap.IsInsideGap(a.UT);
        }

        // ================================================================
        // Contracts
        // ================================================================

        /// <summary>
        /// Pure: the contracts the ledger holds Active at ResumeUT (accepted at or before it, no
        /// complete / fail / cancel row at or before it, deadline not already passed by the last
        /// Parsek save), mapped to their accept row.
        /// </summary>
        internal static Dictionary<string, GameAction> LedgerActiveContractsAtResume(
            IReadOnlyList<GameAction> effectiveActions, GapTakeoverRecord gap)
        {
            var active = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (effectiveActions == null || gap == null)
                return active;
            var ordered = new List<GameAction>();
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (a != null && !string.IsNullOrEmpty(a.ContractId) && a.UT <= gap.ResumeUT)
                    ordered.Add(a);
            }
            ordered.Sort((x, y) => x.UT.CompareTo(y.UT));
            for (int i = 0; i < ordered.Count; i++)
            {
                GameAction a = ordered[i];
                switch (a.Type)
                {
                    case GameActionType.ContractAccept:
                        active[a.ContractId] = a;
                        break;
                    case GameActionType.ContractComplete:
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        active.Remove(a.ContractId);
                        break;
                }
            }
            var expiredBeforeGap = new List<string>();
            foreach (var kv in active)
            {
                GameAction accept = kv.Value;
                if (!double.IsNaN(accept.DeadlineUT) && accept.DeadlineUT > accept.UT
                    && accept.DeadlineUT <= gap.LastParsekSaveUT)
                    expiredBeforeGap.Add(kv.Key);
            }
            for (int i = 0; i < expiredBeforeGap.Count; i++)
                active.Remove(expiredBeforeGap[i]);
            return active;
        }

        /// <summary>
        /// Pure: the ledger-Active contracts at ResumeUT that stock no longer holds Active. One
        /// that stock filed finished gets the matching outcome row (Completed -> complete,
        /// Failed / DeadlineExpired -> fail, Cancelled -> cancel), every reward and penalty 0;
        /// one in neither stock list gets a cancel row (stock dropped it) unless its contract
        /// type is no longer registered (<paramref name="isTypeRegistered"/>: a removed mod,
        /// today's skip keeps it).
        /// </summary>
        internal static List<GameAction> SelectContractOutcomes(
            GapTakeoverRecord gap,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyCollection<string> stockCurrentIds,
            IReadOnlyList<FinishedContract> stockFinished,
            Func<string, bool> isTypeRegistered,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null)
                return rows;
            Dictionary<string, GameAction> active = LedgerActiveContractsAtResume(effectiveActions, gap);
            var current = new HashSet<string>(StringComparer.Ordinal);
            if (stockCurrentIds != null)
                foreach (string id in stockCurrentIds)
                    if (!string.IsNullOrEmpty(id))
                        current.Add(id);
            var finished = new Dictionary<string, FinishedState>(StringComparer.Ordinal);
            if (stockFinished != null)
                for (int i = 0; i < stockFinished.Count; i++)
                    if (!string.IsNullOrEmpty(stockFinished[i].Guid))
                        finished[stockFinished[i].Guid] = stockFinished[i].State;

            var ids = new List<string>(active.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                GameAction accept = active[id];
                stats.Observed++;
                FinishedState state;
                if (finished.TryGetValue(id, out state))
                {
                    rows.Add(Stamp(BuildOutcomeRow(accept, state), gap));
                    stats.Filed++;
                }
                else if (current.Contains(id))
                {
                    // Still in stock's list (Active): nothing ended in the gap.
                }
                else if (isTypeRegistered != null && !isTypeRegistered(accept.ContractType))
                {
                    stats.Skipped++;
                }
                else
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.ContractCancel,
                        ContractId = id,
                        ContractTitle = accept.ContractTitle,
                    }, gap));
                    stats.Filed++;
                }
            }
            return rows;
        }

        private static GameAction BuildOutcomeRow(GameAction accept, FinishedState state)
        {
            var row = new GameAction { ContractId = accept.ContractId, ContractTitle = accept.ContractTitle };
            switch (state)
            {
                case FinishedState.Completed: row.Type = GameActionType.ContractComplete; break;
                case FinishedState.Cancelled: row.Type = GameActionType.ContractCancel; break;
                default: row.Type = GameActionType.ContractFail; break;
            }
            return row;
        }

        /// <summary>
        /// Pure: Q2 duplicates among the contracts stock holds Active at the reinstall: a
        /// contract a ledger row dated inside the gap names (the adoption files nothing for it).
        /// </summary>
        internal static int CountContractDuplicates(
            GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions, IReadOnlyCollection<string> stockActiveIds)
        {
            if (gap == null || ledgerActions == null || stockActiveIds == null || stockActiveIds.Count == 0)
                return 0;
            var live = new HashSet<string>(stockActiveIds, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                GameAction a = ledgerActions[i];
                if (IsInsideGapWindow(gap, a) && a.ContractId != null && live.Contains(a.ContractId))
                    seen.Add(a.ContractId);
            }
            return seen.Count;
        }

        // ================================================================
        // Tech
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.ScienceSpending"/> row, cost 0, per node stock
        /// holds researched that the ledger's target set at ResumeUT lacks. A node a ledger row
        /// dated inside the gap researches is a Q2 duplicate.
        /// </summary>
        internal static List<GameAction> SelectTech(
            GapTakeoverRecord gap,
            IReadOnlyCollection<string> stockResearched,
            IReadOnlyCollection<string> ledgerTargetAtResume,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stockResearched == null)
                return rows;
            var target = ledgerTargetAtResume != null
                ? new HashSet<string>(ledgerTargetAtResume, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var gapNamed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (IsInsideGapWindow(gap, a) && a.Type == GameActionType.ScienceSpending
                        && !string.IsNullOrEmpty(a.NodeId))
                        gapNamed.Add(a.NodeId);
                }
            var ids = new List<string>(stockResearched);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (string.IsNullOrEmpty(id))
                    continue;
                stats.Observed++;
                if (gapNamed.Contains(id))
                    stats.Duplicates++;
                if (target.Contains(id))
                    continue;
                rows.Add(Stamp(new GameAction { Type = GameActionType.ScienceSpending, NodeId = id, Cost = 0f }, gap));
                stats.Filed++;
            }
            return rows;
        }

        // ================================================================
        // Facilities
        // ================================================================

        /// <summary>
        /// Pure: the ledger level (1..3) of a facility at ResumeUT: its latest upgrade row at or
        /// before it, else <paramref name="defaultLevel"/> (its install level, else 1).
        /// </summary>
        internal static int LedgerFacilityLevelAtResume(
            string facilityId, GapTakeoverRecord gap, IReadOnlyList<GameAction> effectiveActions,
            Func<string, int> defaultLevel)
        {
            double bestUT = double.NegativeInfinity;
            int level = -1;
            if (effectiveActions != null && gap != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (a == null || a.Type != GameActionType.FacilityUpgrade
                        || !string.Equals(a.FacilityId, facilityId, StringComparison.Ordinal)
                        || a.UT > gap.ResumeUT || a.UT < bestUT)
                        continue;
                    bestUT = a.UT;
                    level = a.ToLevel;
                }
            if (level >= 1)
                return level;
            return defaultLevel != null ? defaultLevel(facilityId) : 1;
        }

        /// <summary>
        /// Pure: one <see cref="GameActionType.FacilityUpgrade"/> row, cost 0, per facility
        /// stock holds above the ledger's level at ResumeUT (<paramref name="stockLedgerLevels"/>
        /// in ledger levels 1..3). A facility stock holds below it is reported in
        /// <paramref name="belowWalk"/> (stock has no downgrade to take over).
        /// </summary>
        internal static List<GameAction> SelectFacilities(
            GapTakeoverRecord gap,
            IReadOnlyDictionary<string, int> stockLedgerLevels,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<GameAction> ledgerActions,
            Func<string, int> defaultLevel,
            List<string> belowWalk,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stockLedgerLevels == null)
                return rows;
            var ids = new List<string>(stockLedgerLevels.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (string.IsNullOrEmpty(id))
                    continue;
                stats.Observed++;
                int live = stockLedgerLevels[id];
                int walk = LedgerFacilityLevelAtResume(id, gap, effectiveActions, defaultLevel);
                if (HasGapRow(gap, ledgerActions, a => a.Type == GameActionType.FacilityUpgrade
                        && string.Equals(a.FacilityId, id, StringComparison.Ordinal)))
                    stats.Duplicates++;
                if (live > walk)
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.FacilityUpgrade,
                        FacilityId = id,
                        ToLevel = live,
                        FacilityCost = 0f,
                    }, gap));
                    stats.Filed++;
                }
                else if (live < walk)
                {
                    stats.Skipped++;
                    belowWalk?.Add(string.Format(IC, "{0} live={1} ledger={2}", id, live, walk));
                }
            }
            return rows;
        }

        private static bool HasGapRow(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<GameAction, bool> match)
        {
            if (ledgerActions == null)
                return false;
            for (int i = 0; i < ledgerActions.Count; i++)
                if (IsInsideGapWindow(gap, ledgerActions[i]) && match(ledgerActions[i]))
                    return true;
            return false;
        }

        // ================================================================
        // Milestones
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.MilestoneAchievement"/> row, rewards 0, per
        /// one-shot progress node complete in stock that neither the save's progress seed nor
        /// any ledger row or captured event knows (<paramref name="captureNowOneShots"/> are the
        /// one-shots of <c>PreLedgerProgressSeed.Capture</c> over the live tree now, which already
        /// leaves out every node a row or event names; <paramref name="seededOneShots"/> those
        /// of the save's captured seed). A complete node (<paramref name="liveCompleteIds"/>) a
        /// row dated inside the gap names is a Q2 duplicate.
        /// </summary>
        internal static List<GameAction> SelectMilestones(
            GapTakeoverRecord gap,
            IEnumerable<string> captureNowOneShots,
            IEnumerable<string> seededOneShots,
            IEnumerable<string> liveCompleteIds,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || captureNowOneShots == null)
                return rows;
            var ids = new List<string>(captureNowOneShots);
            ids.Sort(StringComparer.Ordinal);
            var seeded = seededOneShots != null
                ? new HashSet<string>(seededOneShots, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.IsNullOrEmpty(ids[i]))
                    continue;
                stats.Observed++;
                if (seeded.Contains(ids[i]))
                    continue;
                rows.Add(Stamp(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = ids[i] }, gap));
                stats.Filed++;
            }
            if (liveCompleteIds != null && ledgerActions != null)
            {
                var complete = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in liveCompleteIds)
                    if (!string.IsNullOrEmpty(id))
                        complete.Add(id);
                var dup = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (IsInsideGapWindow(gap, a) && a.Type == GameActionType.MilestoneAchievement
                        && a.MilestoneId != null && complete.Contains(a.MilestoneId))
                        dup.Add(a.MilestoneId);
                }
                stats.Duplicates = dup.Count;
            }
            return rows;
        }

        // ================================================================
        // Subject science
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.ScienceEarning"/> row per subject whose live
        /// science exceeds what the save's subject seed and every ledger row and pending capture
        /// already hold for it by more than <see cref="PreLedgerSubjectSeed.MinSeedScience"/>
        /// (<paramref name="captureNow"/> is <see cref="PreLedgerSubjectSeed.Capture"/> now). It
        /// carries that amount: the pool reference steps it as stock-applied, so the science
        /// pool is not paid twice (the pool change shrinks by the same amount).
        /// </summary>
        internal static List<GameAction> SelectSubjects(
            GapTakeoverRecord gap,
            PreLedgerSubjectSeed captureNow,
            PreLedgerSubjectSeed existingSeed,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || captureNow == null)
                return rows;
            var ids = new List<string>(captureNow.Subjects.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                stats.Observed++;
                PreLedgerSubjectSeed.Entry now = captureNow.Subjects[id];
                double seeded = 0.0;
                PreLedgerSubjectSeed.Entry old;
                if (existingSeed != null && existingSeed.Subjects.TryGetValue(id, out old))
                    seeded = old.Science;
                double gain = now.Science - seeded;
                if (HasGapRow(gap, ledgerActions, a => a.Type == GameActionType.ScienceEarning
                        && string.Equals(a.SubjectId, id, StringComparison.Ordinal)))
                    stats.Duplicates++;
                if (gain < PreLedgerSubjectSeed.MinSeedScience)
                    continue;
                rows.Add(Stamp(new GameAction
                {
                    Type = GameActionType.ScienceEarning,
                    SubjectId = id,
                    ScienceAwarded = (float)gain,
                    SubjectMaxValue = (float)now.Cap,
                    ScienceGainMultiplier = 1f,
                }, gap));
                stats.Filed++;
            }
            return rows;
        }

        // ================================================================
        // Strategies
        // ================================================================

        /// <summary>One stock strategy at the reinstall.</summary>
        internal struct LiveStrategy
        {
            public string Id;
            public bool IsActive;
            public float Factor;
            public StrategyResource Source;
            public StrategyResource Target;
        }

        /// <summary>
        /// Pure: the strategies the ledger manages (any row of any state names them) whose state
        /// at ResumeUT (the latest activate / deactivate row at or before it) differs from stock's:
        /// stock-active -> an activate row with stock's commitment and no setup cost;
        /// ledger-active, stock-inactive -> a deactivate row. Unmanaged strategies stay stock's.
        /// </summary>
        internal static List<GameAction> SelectStrategies(
            GapTakeoverRecord gap,
            IReadOnlyList<LiveStrategy> stock,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stock == null)
                return rows;
            var managed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a != null && !string.IsNullOrEmpty(a.StrategyId)
                        && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate))
                        managed.Add(a.StrategyId);
                }
            var latestUT = new Dictionary<string, double>(StringComparer.Ordinal);
            var activeAtResume = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (effectiveActions != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (a == null || string.IsNullOrEmpty(a.StrategyId) || a.UT > gap.ResumeUT)
                        continue;
                    if (a.Type != GameActionType.StrategyActivate && a.Type != GameActionType.StrategyDeactivate)
                        continue;
                    double prev;
                    if (latestUT.TryGetValue(a.StrategyId, out prev) && prev > a.UT)
                        continue;
                    latestUT[a.StrategyId] = a.UT;
                    activeAtResume[a.StrategyId] = a.Type == GameActionType.StrategyActivate;
                }
            var sorted = new List<LiveStrategy>(stock);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
            for (int i = 0; i < sorted.Count; i++)
            {
                LiveStrategy s = sorted[i];
                if (string.IsNullOrEmpty(s.Id))
                    continue;
                stats.Observed++;
                if (!managed.Contains(s.Id))
                    continue;
                if (HasGapRow(gap, ledgerActions, a => string.Equals(a.StrategyId, s.Id, StringComparison.Ordinal)
                        && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate)))
                    stats.Duplicates++;
                bool ledgerOn;
                activeAtResume.TryGetValue(s.Id, out ledgerOn);
                if (s.IsActive && !ledgerOn)
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.StrategyActivate,
                        StrategyId = s.Id,
                        SourceResource = s.Source,
                        TargetResource = s.Target,
                        Commitment = s.Factor,
                    }, gap));
                    stats.Filed++;
                }
                else if (!s.IsActive && ledgerOn)
                {
                    rows.Add(Stamp(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = s.Id }, gap));
                    stats.Filed++;
                }
            }
            return rows;
        }

        // ================================================================
        // Kerbals
        // ================================================================

        /// <summary>One Crew-type kerbal of stock's roster at the reinstall.</summary>
        internal struct LiveKerbal
        {
            public string Name;
            public string Trait;
            public string Gender;
            public int Level;
            public float Courage;
            public float Stupidity;
            public bool Veteran;
            public bool Badass;
            public bool AvailableOrAssigned;
        }

        /// <summary>
        /// Pure: one <see cref="GameActionType.KerbalHire"/> row, hire cost 0, carrying his
        /// stats, per Available or Assigned crew kerbal that no ledger row of any state, no
        /// baseline taken before the gap and no other known name holds (hired in the gap). A
        /// kerbal a row dated inside the gap names is a Q2 duplicate.
        /// </summary>
        internal static List<GameAction> SelectKerbals(
            GapTakeoverRecord gap,
            IReadOnlyList<LiveKerbal> roster,
            IReadOnlyList<GameAction> ledgerActions,
            IEnumerable<string> otherKnownNames,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || roster == null)
                return rows;
            var known = new HashSet<string>(StringComparer.Ordinal);
            var gapNamed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a == null)
                        continue;
                    if (!string.IsNullOrEmpty(a.KerbalName))
                    {
                        known.Add(a.KerbalName);
                        if (IsInsideGapWindow(gap, a))
                            gapNamed.Add(a.KerbalName);
                    }
                    if (!string.IsNullOrEmpty(a.ReplacesKerbal))
                        known.Add(a.ReplacesKerbal);
                }
            if (otherKnownNames != null)
                foreach (string n in otherKnownNames)
                    if (!string.IsNullOrEmpty(n))
                        known.Add(n);
            var sorted = new List<LiveKerbal>(roster);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            for (int i = 0; i < sorted.Count; i++)
            {
                LiveKerbal k = sorted[i];
                if (string.IsNullOrEmpty(k.Name) || !k.AvailableOrAssigned)
                    continue;
                stats.Observed++;
                if (gapNamed.Contains(k.Name))
                    stats.Duplicates++;
                if (known.Contains(k.Name))
                    continue;
                rows.Add(Stamp(new GameAction
                {
                    Type = GameActionType.KerbalHire,
                    KerbalName = k.Name,
                    KerbalRole = k.Trait,
                    HireCost = 0f,
                    KerbalGender = string.IsNullOrEmpty(k.Gender) ? "Male" : k.Gender,
                    KerbalLevel = k.Level,
                    Courage = k.Courage,
                    Stupidity = k.Stupidity,
                    KerbalVeteran = k.Veteran,
                    KerbalBadass = k.Badass,
                }, gap));
                stats.Filed++;
            }
            return rows;
        }

        /// <summary>Formats one category's summary counters.</summary>
        internal static string FormatStats(SelectStats s)
        {
            return string.Format(IC, "observed={0} filed={1} duplicates={2} skipped={3}",
                s.Observed, s.Filed, s.Duplicates, s.Skipped);
        }
    }
}
