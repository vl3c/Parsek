using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Parsek
{
    /// <summary>
    /// Keeps stock from paying a once-ever world-first that the committed timeline already
    /// credits (todo WORLD-FIRST-REEARNED-AFTER-REWIND-PAID-AGAIN).
    ///
    /// <para>Stock pays a world-first only while its progress node is not complete: every
    /// once-ever handler (decompiled KSP 1.12.5 <c>FlagPlant.OnFlagPlant</c>,
    /// <c>SurfaceEVA.OnGoEVA</c>, <c>CelestialBodyLanding</c>, <c>CelestialBodyOrbit</c>, ...)
    /// runs <c>if (!IsComplete) { Complete(); AwardProgressStandard(...); }</c>. After a
    /// rewind the loaded save has the node unreached and the committed row lies ahead of the
    /// clock. When the clock passes that row, <see cref="KspStatePatcher.PatchMilestones"/>
    /// would set the node achieved, but every patch is deferred while a recorder lives
    /// (<c>LedgerOrchestrator.GetKspPatchDeferralReason</c>) and a flight at 1x runs no recalc
    /// at all. A later flight that re-earns the node is then paid by stock again, the walk
    /// zeroes its row as a duplicate (<see cref="MilestonesModule"/>: first in UT order wins)
    /// and the stock pool reference keeps the payout as a leak, so the player is paid twice.</para>
    ///
    /// <para>This pass marks such a node complete the way <see cref="KspStatePatcher.PatchMilestones"/>
    /// does (the private <c>reached</c> / <c>complete</c> fields, no <c>Complete()</c>, no
    /// GameEvents, no reward) as soon as the clock is at or past a committed row for it, and
    /// it runs whether or not the KSP patch is deferred. It is add-only: it never clears a
    /// node, so a live flight's own uncommitted progress is never undone. The committed set
    /// is the walk's own input (<see cref="EffectiveState.ComputeELS"/>) at the clock, minus
    /// the rows of a live Re-Fly session's suppressed subtree (the origin being re-flown:
    /// a merge tombstones its milestone rows, so the attempt must be able to earn the node
    /// itself).</para>
    ///
    /// <para>World records (design 7.9, section 3.15 step 4): stock pays a record threshold
    /// while the node's band is below it, so a band a rewind's authoritative patch lowered is
    /// paid again by a re-climbing flight. The same pass raises each record node's band to
    /// the committed count at the clock (the pre-ledger seed plus the counted first payments of
    /// the committed record rows at or before it, counted by the walk's own
    /// <see cref="RecordThresholdBook"/>) when that is above the count stock's live state
    /// says it already paid. Add-only too: a band is never lowered, nothing is paid and no
    /// event fires.</para>
    ///
    /// <para>Design 3.15 step 5 (prevention, owner ruling 2026-10-26) generalises the pass to
    /// every registered kind whose stock state records "already paid"
    /// (<see cref="IsMirroredRow"/>): a subject's science (the subject mirror
    /// <see cref="Patches.ScienceSubjectPatch"/> reads, so stock's diminishing returns count
    /// it), a contract parameter (completed without reward on its live Active contract), a
    /// contract's end (an Active contract the committed timeline already completed, failed or
    /// cancelled is filed into stock's finished list the way the full patch files it: no
    /// <c>SetState</c>, no reward, penalty or message; todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK)
    /// and a resource scan (unlocked). All add-only, all inside the replay suppression. A purchase
    /// is not mirrored: it takes effect only in the update that charges it. What stock still
    /// pays past this pass is taken back by the next update (<see cref="StockShadowTakeBack"/>).</para>
    /// </summary>
    internal static class CommittedMilestoneReach
    {
        internal const string Tag = "CommittedMilestones";
        private const int IdSampleCap = 10;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Test seam: the progress tree the live pass patches (null reads stock's).</summary>
        internal static Func<ProgressTree> ProgressTreeProviderForTesting;

        /// <summary>Test seam: the recording ids the live pass excludes (null reads the Re-Fly marker).</summary>
        internal static Func<ICollection<string>> SuppressedRecordingIdsProviderForTesting;

        /// <summary>Test seam: completes stock parameters silently (null: the live contract system).
        /// Returns how many it completed.</summary>
        internal static Func<IReadOnlyList<CreditedContractParameter>, double, int> ContractParameterMirrorForTesting;

        /// <summary>Test seam: closes stock's Active contracts the committed timeline ended (null:
        /// the live contract system). Returns how many it closed.</summary>
        internal static Func<IReadOnlyList<CommittedContractOutcome>, double, int> ContractOutcomeMirrorForTesting;

        /// <summary>Test seam: unlocks committed scans (null: the live resource map). Returns
        /// how many it unlocked.</summary>
        internal static Func<IReadOnlyList<GameAction>, double, int> ResourceScanMirrorForTesting;

        internal static void ResetForTesting()
        {
            ProgressTreeProviderForTesting = null;
            SuppressedRecordingIdsProviderForTesting = null;
            SeedRecordCountsProviderForTesting = null;
            ContractParameterMirrorForTesting = null;
            ContractOutcomeMirrorForTesting = null;
            ResourceScanMirrorForTesting = null;
            subjectScienceMirror = new Dictionary<string, double>(StringComparer.Ordinal);
            subjectScienceMirrorClock = double.NaN;
        }

        /// <summary>The outcome of one pass over the progress tree.</summary>
        internal struct ReachCounts
        {
            internal int Marked;
            internal int AlreadyComplete;
            internal int SkippedRecordNodes;
            /// <summary>Record nodes whose band this pass raised.</summary>
            internal int RecordBandsRaised;
            /// <summary>Record nodes whose live band was already at or above the committed count.</summary>
            internal int RecordBandsAtOrAbove;
            /// <summary>Parent (body) nodes this pass set reached because a subtree node is reached.</summary>
            internal int ParentsReached;
            /// <summary>Record nodes this pass set to a committed unpaid reach (todo
            /// REPLAY-RECORD-UNPAID-REACH-LOST).</summary>
            internal int RecordReachesRaised;
            /// <summary>Record nodes whose live record already holds the committed unpaid reach.</summary>
            internal int RecordReachesAtOrAbove;
            /// <summary>Record nodes with a committed unpaid reach left alone because a threshold
            /// is paid (live or committed), or the reach is not inside the unpaid band.</summary>
            internal int RecordReachesSkipped;
        }

        /// <summary>
        /// Pure: true for a ledger row this pass treats as a committed once-ever earning:
        /// a <see cref="GameActionType.MilestoneAchievement"/> with an id that is not one of
        /// stock's repeatable world-record nodes.
        /// </summary>
        internal static bool IsOnceEverMilestoneRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.MilestoneAchievement
                && !string.IsNullOrEmpty(action.MilestoneId)
                && !MilestonesModule.IsRepeatableWorldRecordMilestone(action.MilestoneId);
        }

        /// <summary>
        /// Pure: true for a committed world-record row that stands for at least one threshold
        /// (it names them, or its count is above 0). A completion row (no threshold) is not.
        /// </summary>
        internal static bool IsRecordThresholdRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.MilestoneAchievement
                && MilestonesModule.IsRepeatableWorldRecordMilestone(action.MilestoneId ?? "")
                && ((action.MilestoneRecordBand != null && action.MilestoneRecordBand.Count > 0)
                    || MilestonesModule.GetRepresentedRecordThresholds(action) > 0);
        }

        /// <summary>Pure: a milestone row the mirror acts on (a once-ever row or a record
        /// threshold row).</summary>
        internal static bool IsMirroredMilestoneRow(GameAction action)
        {
            return IsOnceEverMilestoneRow(action) || IsRecordThresholdRow(action);
        }

        /// <summary>Pure: a science row whose subject stock caps by its own running total.</summary>
        internal static bool IsSubjectScienceRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.ScienceEarning
                && !string.IsNullOrEmpty(action.SubjectId)
                && action.ScienceAwarded > 0f;
        }

        /// <summary>Pure: a contract parameter completion stock pays once while its parameter
        /// is not Complete.</summary>
        internal static bool IsContractParameterRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.ContractParameterComplete
                && !string.IsNullOrEmpty(action.ContractId)
                && !string.IsNullOrEmpty(action.ContractParameterId);
        }

        /// <summary>Pure: a contract's end stock would pay or charge on its own transition out
        /// of Active (a completion, a fail or a cancel).</summary>
        internal static bool IsContractOutcomeRow(GameAction action)
        {
            return action != null
                && (action.Type == GameActionType.ContractComplete
                    || action.Type == GameActionType.ContractFail
                    || action.Type == GameActionType.ContractCancel)
                && !string.IsNullOrEmpty(action.ContractId);
        }

        /// <summary>Pure: a resource scan stock records per body or biome.</summary>
        internal static bool IsResourceScanRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.ResourceScanUnlocked
                && !string.IsNullOrEmpty(action.ScanBodyName);
        }

        /// <summary>
        /// Pure: a row of a kind whose stock state records "already paid" and that this pass
        /// mirrors (design 3.15 step 5, prevention): a world-first, a record threshold, a
        /// subject's science, a contract parameter, a contract's outcome, a resource scan. The
        /// clock cursor fires when the clock passes any of them. A purchase is not mirrored
        /// here: it takes effect only in the update that charges it (3.13 part 3), and the
        /// flight scene that runs this pass offers no purchase.
        /// </summary>
        internal static bool IsMirroredRow(GameAction action)
        {
            return IsMirroredMilestoneRow(action)
                || IsSubjectScienceRow(action)
                || IsContractParameterRow(action)
                || IsContractOutcomeRow(action)
                || IsResourceScanRow(action);
        }

        /// <summary>
        /// Pure: the rows of <paramref name="actions"/> matching <paramref name="kind"/> at or
        /// before <paramref name="clockUT"/>, without the rows tagged to a recording in
        /// <paramref name="excludedRecordingIds"/> (counted in <paramref name="excludedRows"/>).
        /// </summary>
        internal static List<GameAction> CollectRowsAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds, Func<GameAction, bool> kind,
            out int excludedRows)
        {
            excludedRows = 0;
            var rows = new List<GameAction>();
            if (actions == null || kind == null || double.IsNaN(clockUT))
                return rows;
            foreach (var a in actions)
            {
                if (!kind(a) || a.UT > clockUT)
                    continue;
                if (excludedRecordingIds != null && !string.IsNullOrEmpty(a.RecordingId)
                    && excludedRecordingIds.Contains(a.RecordingId))
                {
                    excludedRows++;
                    continue;
                }
                rows.Add(a);
            }
            return rows;
        }

        /// <summary>
        /// Pure: each subject's committed science at <paramref name="clockUT"/> (subject units,
        /// capped in walk order by <see cref="LedgerOrchestrator.BuildCommittedScienceSubjectCredits"/>,
        /// the walk's own cap rule), on top of what <paramref name="seed"/> says the subject held
        /// before Parsek.
        /// </summary>
        internal static Dictionary<string, double> CollectCommittedSubjectScienceAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds, out int excludedRows,
            PreLedgerSubjectSeed seed = null)
        {
            var result = new Dictionary<string, double>(StringComparer.Ordinal);
            List<GameAction> rows = CollectRowsAtOrBefore(actions, clockUT, excludedRecordingIds,
                IsSubjectScienceRow, out excludedRows);
            if (rows.Count == 0)
                return result;
            var pairs = LedgerOrchestrator.BuildCommittedScienceSubjectCredits(rows, out int _, seed);
            for (int i = 0; i < pairs.Count; i++)
                result[pairs[i].Key] = pairs[i].Value;
            return result;
        }

        /// <summary>
        /// Pure: the contract parameters the committed timeline completed at or before
        /// <paramref name="clockUT"/>, one per (contract, parameter), earliest credited row
        /// first. A row the walk did not credit (<see cref="GameAction.Effective"/> false: the
        /// contract already completed or ended, the parameter already paid) is not mirrored,
        /// the same set the full patch completes (<see cref="ContractsModule.GetCreditedParameters"/>).
        /// </summary>
        internal static List<CreditedContractParameter> CollectCommittedParametersAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds, out int excludedRows)
        {
            List<GameAction> rows = CollectRowsAtOrBefore(actions, clockUT, excludedRecordingIds,
                IsContractParameterRow, out excludedRows);
            rows.Sort((x, y) => x.UT.CompareTo(y.UT));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<CreditedContractParameter>();
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction a = rows[i];
                if (!a.Effective)
                    continue;
                if (!seen.Add(ContractsModule.ContractParameterCreditKey(a.ContractId, a.ContractParameterId)))
                    continue;
                result.Add(new CreditedContractParameter
                {
                    ContractId = a.ContractId,
                    ParameterId = a.ContractParameterId,
                    UT = a.UT,
                });
            }
            return result;
        }

        /// <summary>
        /// Pure (todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK): the contract outcomes the
        /// committed timeline reached at or before <paramref name="clockUT"/>, sorted by UT.
        /// Only a row the walk counted (<see cref="GameAction.Effective"/>: the first end of
        /// its lifecycle) is taken, the end the full patch files the contract in
        /// (<see cref="ContractsModule.GetTerminalContractOutcomes"/>). A fail at or after its
        /// accept's deadline is the expiry; it is taken only when stock really recorded it
        /// (a capture number, not Parsek-authored), the rule the walk's outcome witness uses:
        /// a fail the walk synthesized at a deadline carries its penalty only when stock itself
        /// expires the contract, so closing the contract for it would lose that penalty. A
        /// cancel stock made because the requirements were lost reads
        /// <see cref="ContractTerminalOutcome.RequirementsLost"/>. Rows of a live Re-Fly
        /// session's suppressed subtree are left out (counted in <paramref name="excludedRows"/>).
        /// </summary>
        internal static List<CommittedContractOutcome> CollectCommittedContractOutcomesAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds, out int excludedRows)
        {
            List<GameAction> all = actions as List<GameAction>
                ?? (actions != null ? new List<GameAction>(actions) : new List<GameAction>());
            List<GameAction> rows = CollectRowsAtOrBefore(all, clockUT, excludedRecordingIds,
                IsContractOutcomeRow, out excludedRows);
            var result = new List<CommittedContractOutcome>();
            if (rows.Count == 0)
                return result;
            rows.Sort((x, y) => x.UT.CompareTo(y.UT));
            Dictionary<string, List<GameAction>> acceptHistory = null;
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction a = rows[i];
                if (!a.Effective)
                    continue;
                ContractTerminalOutcome outcome;
                switch (a.Type)
                {
                    case GameActionType.ContractComplete:
                        outcome = ContractTerminalOutcome.Completed;
                        break;
                    case GameActionType.ContractFail:
                        if (acceptHistory == null)
                            acceptHistory = GameActionDisplay.BuildContractAcceptHistory(all);
                        if (GameActionDisplay.IsExpiredContractFail(a,
                                GameActionDisplay.FindAcceptForOutcome(acceptHistory, a)))
                        {
                            if (a.CaptureSequence <= 0 || a.ParsekAuthored)
                                continue;
                            outcome = ContractTerminalOutcome.DeadlineExpired;
                        }
                        else
                        {
                            outcome = ContractTerminalOutcome.Failed;
                        }
                        break;
                    default:
                        outcome = a.ContractRequirementsLost
                            ? ContractTerminalOutcome.RequirementsLost
                            : ContractTerminalOutcome.Cancelled;
                        break;
                }
                result.Add(new CommittedContractOutcome
                {
                    ContractId = a.ContractId,
                    Outcome = outcome,
                    UT = a.UT,
                });
            }
            return result;
        }

        // ------------------------------------------------------------------
        // Subject science mirror (read by ScienceSubjectPatch)
        // ------------------------------------------------------------------

        private static Dictionary<string, double> subjectScienceMirror =
            new Dictionary<string, double>(StringComparer.Ordinal);
        private static double subjectScienceMirrorClock = double.NaN;

        /// <summary>
        /// The committed science of <paramref name="subjectId"/> at the clock of the last
        /// pass, while the KSP patch is deferred. <see cref="Patches.ScienceSubjectPatch"/>
        /// injects the larger of it and the walk's own credited total, so stock's diminishing
        /// returns count science a committed row earned before the clock even when the last
        /// walk stopped short of it (a cutoff walk after a rewind).
        /// </summary>
        internal static bool TryGetMirroredSubjectScience(string subjectId, out double science)
        {
            science = 0.0;
            return subjectId != null && subjectScienceMirror.TryGetValue(subjectId, out science)
                && science > 0.0;
        }

        internal static int MirroredSubjectCount => subjectScienceMirror.Count;

        /// <summary>
        /// Drops the subject mirror: a patch that is not deferred leaves the walk's module
        /// authoritative at its own clock, so the mirror bridges only a deferred stretch.
        /// </summary>
        internal static void ClearSubjectScienceMirror(string reason)
        {
            if (subjectScienceMirror.Count == 0)
                return;
            ParsekLog.Verbose(Tag,
                $"Subject science mirror cleared ({reason ?? "unspecified"}): " +
                $"subjects={subjectScienceMirror.Count.ToString(IC)} " +
                $"clock={subjectScienceMirrorClock.ToString("R", IC)}");
            subjectScienceMirror = new Dictionary<string, double>(StringComparer.Ordinal);
            subjectScienceMirrorClock = double.NaN;
        }

        /// <summary>
        /// Pure: the committed band of each world-record node at <paramref name="clockUT"/>:
        /// the pre-ledger seed (<paramref name="seedCounts"/>) plus the counted first payments of
        /// the record rows of <paramref name="actions"/> at or before the clock, walked in the
        /// walk's own order through <see cref="RecordThresholdBook"/> so the mirror and the
        /// replay count alike. Rows tagged to a recording in
        /// <paramref name="excludedRecordingIds"/> (a live Re-Fly session's suppressed
        /// subtree) are left out and counted in <paramref name="excludedRows"/>. Only ids with
        /// a row in the window are returned.
        /// </summary>
        internal static Dictionary<string, int> CollectCommittedRecordCountsAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds,
            IReadOnlyDictionary<string, int> seedCounts,
            out int excludedRows)
        {
            excludedRows = 0;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (actions == null || double.IsNaN(clockUT))
                return counts;

            var rows = new List<GameAction>();
            foreach (var a in actions)
            {
                if (!IsRecordThresholdRow(a) || a.UT > clockUT)
                    continue;
                if (excludedRecordingIds != null && !string.IsNullOrEmpty(a.RecordingId)
                    && excludedRecordingIds.Contains(a.RecordingId))
                {
                    excludedRows++;
                    continue;
                }
                rows.Add(a);
            }
            if (rows.Count == 0)
                return counts;

            // Stable, like the walk's own sort (equal keys keep the ledger order).
            rows = rows.OrderBy(a => a, Comparer<GameAction>.Create(RecalculationEngine.CompareWalkOrder))
                .ToList();
            var book = new RecordThresholdBook();
            book.Reset(seedCounts);
            for (int i = 0; i < rows.Count; i++)
                book.Credit(rows[i]);
            for (int i = 0; i < rows.Count; i++)
            {
                string id = rows[i].MilestoneId;
                if (!counts.ContainsKey(id))
                    counts[id] = book.GetCreditedCount(id);
            }
            return counts;
        }

        /// <summary>
        /// Pure: the once-ever milestone ids <paramref name="actions"/> credit at or before
        /// <paramref name="clockUT"/>, skipping rows tagged to a recording in
        /// <paramref name="excludedRecordingIds"/>. The earliest row of an id is the one the
        /// walk credits, so an id is in the set exactly when the walk at this clock credits it
        /// from a row. <paramref name="excludedRows"/> counts the rows the exclusion dropped.
        /// </summary>
        internal static HashSet<string> CollectCreditedAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT,
            ICollection<string> excludedRecordingIds, out int excludedRows)
        {
            excludedRows = 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (actions == null || double.IsNaN(clockUT))
                return ids;
            foreach (var a in actions)
            {
                if (!IsOnceEverMilestoneRow(a) || a.UT > clockUT)
                    continue;
                if (excludedRecordingIds != null && !string.IsNullOrEmpty(a.RecordingId)
                    && excludedRecordingIds.Contains(a.RecordingId))
                {
                    excludedRows++;
                    continue;
                }
                ids.Add(a.MilestoneId);
            }
            return ids;
        }

        /// <summary>
        /// Pure: per once-ever milestone id, the row the walk credits at or before
        /// <paramref name="clockUT"/> (the earliest by UT, the first listed on a tie), skipping
        /// rows tagged to a recording in <paramref name="excludedRecordingIds"/>. Its UT and
        /// stock details are what a marked node gets (todo REPLAY-MILESTONE-DETAILS-LOST).
        /// </summary>
        internal static Dictionary<string, GameAction> CollectCreditingRowsAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT, ICollection<string> excludedRecordingIds)
        {
            var rows = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (actions == null || double.IsNaN(clockUT))
                return rows;
            foreach (var a in actions)
            {
                if (!IsOnceEverMilestoneRow(a) || a.UT > clockUT)
                    continue;
                if (excludedRecordingIds != null && !string.IsNullOrEmpty(a.RecordingId)
                    && excludedRecordingIds.Contains(a.RecordingId))
                    continue;
                GameAction current;
                if (!rows.TryGetValue(a.MilestoneId, out current) || a.UT < current.UT)
                    rows[a.MilestoneId] = a;
            }
            return rows;
        }

        /// <summary>
        /// Pure: true for a <see cref="GameActionType.MilestoneKindAchieved"/> row naming a
        /// milestone (todo REPLAY-MANNED-UPGRADE-LOST).
        /// </summary>
        internal static bool IsMilestoneKindRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.MilestoneKindAchieved
                && !string.IsNullOrEmpty(action.MilestoneId);
        }

        /// <summary>
        /// Pure: true for a <see cref="GameActionType.MilestoneRecordReached"/> row naming a
        /// world record with a usable value (todo REPLAY-RECORD-UNPAID-REACH-LOST).
        /// </summary>
        internal static bool IsRecordReachRow(GameAction action)
        {
            return action != null
                && action.Type == GameActionType.MilestoneRecordReached
                && !string.IsNullOrEmpty(action.MilestoneId)
                && MilestonesModule.IsRepeatableWorldRecordMilestone(action.MilestoneId)
                && MilestonesModule.IsUsableRecordReach(action.MilestoneRecordReach, action.UT);
        }

        /// <summary>
        /// Pure: per world record, the highest unpaid reach the reach rows at or before
        /// <paramref name="clockUT"/> give and that row's UT (the earliest on a tie), skipping
        /// rows tagged to a recording in <paramref name="excludedRecordingIds"/> (a live Re-Fly
        /// session's suppressed subtree). <paramref name="excludedRows"/> counts the rows it dropped.
        /// </summary>
        internal static Dictionary<string, MilestonesModule.RecordReach> CollectRecordReachesAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT, ICollection<string> excludedRecordingIds,
            out int excludedRows)
        {
            var reaches = new Dictionary<string, MilestonesModule.RecordReach>(StringComparer.Ordinal);
            List<GameAction> rows = CollectRowsAtOrBefore(actions, clockUT, excludedRecordingIds,
                IsRecordReachRow, out excludedRows);
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction a = rows[i];
                MilestonesModule.RecordReach current;
                if (reaches.TryGetValue(a.MilestoneId, out current)
                    && (current.Value > a.MilestoneRecordReach
                        || (current.Value == a.MilestoneRecordReach && current.UT <= a.UT)))
                    continue;
                reaches[a.MilestoneId] = new MilestonesModule.RecordReach
                {
                    Value = a.MilestoneRecordReach,
                    UT = a.UT,
                };
            }
            return reaches;
        }

        /// <summary>
        /// Pure: per milestone id, the completion kinds the kind rows at or before
        /// <paramref name="clockUT"/> give (each kind's earliest UT), skipping rows tagged to a
        /// recording in <paramref name="excludedRecordingIds"/> (a live Re-Fly session's
        /// suppressed subtree). <paramref name="excludedRows"/> counts the rows it dropped.
        /// </summary>
        internal static Dictionary<string, MilestoneNodeDetails.NodeKinds> CollectKindsAtOrBefore(
            IEnumerable<GameAction> actions, double clockUT, ICollection<string> excludedRecordingIds,
            out int excludedRows)
        {
            var kinds = new Dictionary<string, MilestoneNodeDetails.NodeKinds>(StringComparer.Ordinal);
            List<GameAction> rows = CollectRowsAtOrBefore(actions, clockUT, excludedRecordingIds,
                IsMilestoneKindRow, out excludedRows);
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction a = rows[i];
                MilestoneNodeDetails.NodeKinds current;
                if (!kinds.TryGetValue(a.MilestoneId, out current))
                    current = MilestoneNodeDetails.NodeKinds.None;
                kinds[a.MilestoneId] = MilestoneNodeDetails.AddKind(current, a.MilestoneKind, a.UT);
            }
            return kinds;
        }

        private static MilestoneNodeDetails.NodeKinds KindsOf(
            IDictionary<string, MilestoneNodeDetails.NodeKinds> walkKinds, string milestoneId)
        {
            MilestoneNodeDetails.NodeKinds kinds;
            if (walkKinds != null && milestoneId != null && walkKinds.TryGetValue(milestoneId, out kinds))
                return kinds;
            return MilestoneNodeDetails.NodeKinds.None;
        }

        /// <summary>
        /// Pure: the UT of the earliest mirrored row (<see cref="IsMirroredRow"/>) strictly
        /// after <paramref name="afterUT"/>, or +infinity when there is none.
        /// </summary>
        internal static double NextRowUTAfter(IEnumerable<GameAction> actions, double afterUT)
        {
            double next = double.PositiveInfinity;
            if (actions == null)
                return next;
            foreach (var a in actions)
            {
                // An unpaid record reach is mirrored too (REPLAY-RECORD-UNPAID-REACH-LOST).
                if (!IsMirroredRow(a) && !IsRecordReachRow(a))
                    continue;
                if (a.UT > afterUT && a.UT < next)
                    next = a.UT;
            }
            return next;
        }

        /// <summary>
        /// Pure: the clock a pass may trust. A walk with a real cutoff is at that cutoff
        /// (the time jump's target, the clock cursor's now). Otherwise the live clock, except
        /// while OnLoad runs or a rewind's UT adjustment is pending (both read a clock that is
        /// not the loaded game's yet). NaN, a non-positive value or the walk-everything
        /// sentinel is not a clock: the pass marks nothing (it cannot be undone by itself,
        /// so it never runs on a guess).
        /// </summary>
        internal static double ResolveClockUT(
            double? walkUtCutoff, bool onLoadInProgress, bool rewindUTAdjustmentPending,
            Func<double> liveClockUT)
        {
            if (walkUtCutoff.HasValue && IsRealClock(walkUtCutoff.Value))
                return walkUtCutoff.Value;
            if (onLoadInProgress || rewindUTAdjustmentPending || liveClockUT == null)
                return double.NaN;
            double live = liveClockUT();
            return IsRealClock(live) ? live : double.NaN;
        }

        internal static bool IsRealClock(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut) && ut > 0.0
                && !KerbalsModule.IsNoTimeFilterCutoff(ut);
        }

        /// <summary>
        /// Marks every once-ever node of <paramref name="tree"/> whose qualified id
        /// (bare at the top level, "Parent/NodeId" below it, as
        /// <see cref="KspStatePatcher.PatchProgressNodeTree"/> qualifies it) is in
        /// <paramref name="creditedIds"/> and is not complete: reached and complete are set
        /// through the private fields and no event fires. A complete node is left as it is,
        /// and nothing is ever cleared. Repeatable world-record nodes are skipped. A parent
        /// (body) node with a reached subtree node is set reached the same way
        /// (<see cref="KspStatePatcher.SyncParentReachedToSubtree"/>), because stock saves no
        /// unreached node's subtree (counted in <see cref="ReachCounts.ParentsReached"/>).
        /// <paramref name="markedIds"/> receives the ids it marked complete. A marked node gets
        /// its crediting row's date and stock details from <paramref name="creditingRows"/>
        /// (<see cref="MilestoneNodeDetails.ApplyRow"/>) when given.
        /// </summary>
        internal static void MarkCreditedNodes(
            ProgressTree tree, ISet<string> creditedIds,
            FieldInfo reachedField, FieldInfo completeField, string pathPrefix,
            ref ReachCounts counts, List<string> markedIds,
            IDictionary<string, GameAction> creditingRows = null, double kindClockUT = double.NaN,
            IDictionary<string, MilestoneNodeDetails.NodeKinds> walkKinds = null)
        {
            if (tree == null || creditedIds == null || creditedIds.Count == 0
                || reachedField == null || completeField == null)
                return;

            for (int i = 0; i < tree.Count; i++)
            {
                ProgressNode node = tree[i];
                if (node == null) continue;

                string nodeId = node.Id ?? "";
                string qualifiedId = string.IsNullOrEmpty(pathPrefix)
                    ? nodeId
                    : pathPrefix + "/" + nodeId;

                if (creditedIds.Contains(qualifiedId))
                {
                    if (KspStatePatcher.IsRepeatableRecordType(node))
                    {
                        counts.SkippedRecordNodes++;
                    }
                    else if (node.IsComplete)
                    {
                        counts.AlreadyComplete++;
                        // A node the loaded save completed with one kind, which a later flight
                        // the clock has passed completed with the other (REPLAY-MANNED-UPGRADE-LOST).
                        GameAction completeRow;
                        if (creditingRows != null && creditingRows.TryGetValue(qualifiedId, out completeRow))
                            MilestoneNodeDetails.UpgradeKinds(node, completeRow,
                                MilestoneNodeDetails.ResolveHeldKinds(KindsOf(walkKinds, qualifiedId),
                                    completeRow, kindClockUT),
                                qualifiedId, null);
                    }
                    else
                    {
                        reachedField.SetValue(node, true);
                        completeField.SetValue(node, true);
                        counts.Marked++;
                        markedIds?.Add(qualifiedId);
                        GameAction row;
                        if (creditingRows != null && creditingRows.TryGetValue(qualifiedId, out row))
                            MilestoneNodeDetails.ApplyRow(node, row, qualifiedId, null,
                                MilestoneNodeDetails.ResolveHeldKinds(KindsOf(walkKinds, qualifiedId),
                                    row, kindClockUT));
                    }
                }

                if (node.Subtree != null && node.Subtree.Count > 0)
                {
                    MarkCreditedNodes(node.Subtree, creditedIds, reachedField, completeField,
                        qualifiedId, ref counts, markedIds, creditingRows, kindClockUT, walkKinds);

                    // Add-only: a marked child reaches its parent so stock saves the subtree.
                    if (KspStatePatcher.SyncParentReachedToSubtree(node, reachedField, allowUnreach: false,
                            qualifiedId: qualifiedId)
                        == KspStatePatcher.ParentReachChange.Reach)
                    {
                        counts.ParentsReached++;
                    }
                }
            }
        }

        /// <summary>
        /// Raises every repeatable world-record node of <paramref name="tree"/> whose
        /// qualified id has a committed count in <paramref name="committedCounts"/> above its
        /// live paid count (<see cref="KspStatePatcher.TryRaiseRepeatableRecordBand"/>). Never
        /// lowers a band. <paramref name="raisedIds"/> receives "id:live->committed" for each
        /// raise.
        /// </summary>
        internal static void RaiseCommittedRecordBands(
            ProgressTree tree, IDictionary<string, int> committedCounts,
            FieldInfo reachedField, FieldInfo completeField, string pathPrefix,
            ref ReachCounts counts, List<string> raisedIds)
        {
            if (tree == null || committedCounts == null || committedCounts.Count == 0
                || reachedField == null || completeField == null)
                return;

            for (int i = 0; i < tree.Count; i++)
            {
                ProgressNode node = tree[i];
                if (node == null) continue;

                string nodeId = node.Id ?? "";
                string qualifiedId = string.IsNullOrEmpty(pathPrefix)
                    ? nodeId
                    : pathPrefix + "/" + nodeId;

                if (committedCounts.TryGetValue(qualifiedId, out int committed)
                    && KspStatePatcher.IsRepeatableRecordType(node))
                {
                    if (KspStatePatcher.TryRaiseRepeatableRecordBand(node, committed, qualifiedId,
                        reachedField, completeField, out int livePaid, out bool raised))
                    {
                        if (raised)
                        {
                            counts.RecordBandsRaised++;
                            raisedIds?.Add(qualifiedId + ":" + livePaid.ToString(IC) + "->" + committed.ToString(IC));
                        }
                        else
                        {
                            counts.RecordBandsAtOrAbove++;
                        }
                    }
                }

                if (node.Subtree != null && node.Subtree.Count > 0)
                {
                    RaiseCommittedRecordBands(node.Subtree, committedCounts, reachedField, completeField,
                        qualifiedId, ref counts, raisedIds);
                }
            }
        }

        /// <summary>
        /// Sets every repeatable world-record node of <paramref name="tree"/> with a committed
        /// unpaid reach in <paramref name="reaches"/> reached with that value and the reach row's
        /// date, when its live record is lower or it is unreached (todo
        /// REPLAY-RECORD-UNPAID-REACH-LOST). Add-only and unpaid-only: a node with a committed
        /// threshold at the clock (<paramref name="committedCounts"/>) or a live paid band, a
        /// complete node, and a reach outside the unpaid first band are left alone, and the
        /// record is never lowered. No <c>Reach()</c>, no event, no reward.
        /// <paramref name="raisedIds"/> receives "id:live->reach" for each raise.
        /// </summary>
        internal static void RaiseCommittedUnpaidReaches(
            ProgressTree tree, IDictionary<string, MilestonesModule.RecordReach> reaches,
            IDictionary<string, int> committedCounts,
            FieldInfo reachedField, FieldInfo completeField, string pathPrefix,
            ref ReachCounts counts, List<string> raisedIds)
        {
            if (tree == null || reaches == null || reaches.Count == 0
                || reachedField == null || completeField == null)
                return;

            for (int i = 0; i < tree.Count; i++)
            {
                ProgressNode node = tree[i];
                if (node == null) continue;

                string nodeId = node.Id ?? "";
                string qualifiedId = string.IsNullOrEmpty(pathPrefix)
                    ? nodeId
                    : pathPrefix + "/" + nodeId;

                MilestonesModule.RecordReach reach;
                if (reaches.TryGetValue(qualifiedId, out reach)
                    && KspStatePatcher.IsRepeatableRecordType(node))
                {
                    RaiseUnpaidReach(node, qualifiedId, reach, committedCounts,
                        reachedField, completeField, ref counts, raisedIds);
                }

                if (node.Subtree != null && node.Subtree.Count > 0)
                {
                    RaiseCommittedUnpaidReaches(node.Subtree, reaches, committedCounts,
                        reachedField, completeField, qualifiedId, ref counts, raisedIds);
                }
            }
        }

        // The record patch's own tolerance (KspStatePatcher.RecordStateEpsilon).
        private const double RecordReachEpsilon = 0.000001;

        private static void RaiseUnpaidReach(
            ProgressNode node, string qualifiedId, MilestonesModule.RecordReach reach,
            IDictionary<string, int> committedCounts,
            FieldInfo reachedField, FieldInfo completeField,
            ref ReachCounts counts, List<string> raisedIds)
        {
            int committed;
            if (committedCounts != null && committedCounts.TryGetValue(qualifiedId, out committed)
                && committed > 0)
            {
                counts.RecordReachesSkipped++;
                return;
            }
            if (node.IsComplete
                || !KspStatePatcher.TryReadRepeatableRecordImpliedPaidCount(node, out int livePaid)
                || livePaid > 0)
            {
                counts.RecordReachesSkipped++;
                return;
            }
            if (double.IsNaN(KspStatePatcher.ResolveUnpaidReachInput(node, 0, reach.Value, qualifiedId)))
            {
                counts.RecordReachesSkipped++;
                return;
            }
            double liveRecord = KspStatePatcher.ReadRepeatableRecordValue(node);
            if (node.IsReached && !double.IsNaN(liveRecord)
                && liveRecord >= reach.Value - RecordReachEpsilon)
            {
                counts.RecordReachesAtOrAbove++;
                return;
            }
            if (!KspStatePatcher.PatchRepeatableRecordNode(node, 0, qualifiedId, reachedField, completeField,
                    authoritativeRepeatableRecordState: false, out bool changed, unpaidReach: reach.Value)
                || !changed)
            {
                counts.RecordReachesAtOrAbove++;
                return;
            }
            MilestoneNodeDetails.SyncRecordReachDate(node, reach.UT, bandMoved: true, qualifiedId, null);
            counts.RecordReachesRaised++;
            raisedIds?.Add(qualifiedId + ":" + (double.IsNaN(liveRecord) ? 0.0 : liveRecord).ToString("R", IC)
                + "->" + reach.Value.ToString("R", IC));
        }

        /// <summary>
        /// The live pass: marks stock's progress nodes for every once-ever world-first the
        /// committed ledger credits at or before <paramref name="clockUT"/>. Called from the
        /// deferred branch of the recalculation (a patch held back by a live or pending tree)
        /// and from the flight clock cursor when the clock passes a committed milestone row.
        /// One summary line per pass: Info when it marked a node, otherwise once per change.
        /// </summary>
        internal static int Apply(IEnumerable<GameAction> actions, double clockUT, string reason)
        {
            string why = string.IsNullOrEmpty(reason) ? "unspecified" : reason;
            if (!IsRealClock(clockUT))
            {
                ParsekLog.VerboseOnChange(Tag, "apply-skip|" + why, "clock-not-ready",
                    $"Apply skipped: no trusted clock (reason={why}, " +
                    $"clock={clockUT.ToString("R", IC)}) - the next pass with a clock marks the nodes");
                return 0;
            }

            // An open uninstall gap takeover reads stock's progress and subject science to
            // tell what the gap earned from what the timeline credits (owner ruling 8): a mark
            // made before it captures would read as a gap result and its reward be removed.
            GapTakeoverRecord gapOpen = Ledger.OpenGapTakeover;
            if (UninstallGapTakeover.SkipPatchWhilePending(gapOpen, GapTakeoverRecord.Milestones, "CommittedMilestoneReach.Apply")
                || UninstallGapTakeover.SkipPatchWhilePending(gapOpen, GapTakeoverRecord.Subjects, "CommittedMilestoneReach.Apply(subjects)"))
                return 0;

            ICollection<string> suppressed = ResolveSuppressedRecordingIds();
            // Materialized once: every collection below walks it.
            List<GameAction> rows = actions as List<GameAction>
                ?? (actions != null ? new List<GameAction>(actions) : new List<GameAction>());
            HashSet<string> credited = CollectCreditedAtOrBefore(rows, clockUT, suppressed,
                out int excludedOnceEver);
            Dictionary<string, GameAction> creditingRows = CollectCreditingRowsAtOrBefore(
                rows, clockUT, suppressed);
            Dictionary<string, MilestoneNodeDetails.NodeKinds> walkKinds = CollectKindsAtOrBefore(
                rows, clockUT, suppressed, out int excludedKinds);
            Dictionary<string, int> recordCounts = CollectCommittedRecordCountsAtOrBefore(
                rows, clockUT, suppressed, ResolveSeedRecordCounts(), out int excludedRecord);
            Dictionary<string, double> subjectScience = CollectCommittedSubjectScienceAtOrBefore(
                rows, clockUT, suppressed, out int excludedScience, Ledger.SubjectSeed);
            List<CreditedContractParameter> parameters = CollectCommittedParametersAtOrBefore(
                rows, clockUT, suppressed, out int excludedParameters);
            List<CommittedContractOutcome> outcomes = CollectCommittedContractOutcomesAtOrBefore(
                rows, clockUT, suppressed, out int excludedOutcomes);
            List<GameAction> scanRows = CollectRowsAtOrBefore(
                rows, clockUT, suppressed, IsResourceScanRow, out int excludedScans);
            Dictionary<string, MilestonesModule.RecordReach> recordReaches = CollectRecordReachesAtOrBefore(
                rows, clockUT, suppressed, out int excludedReaches);
            int excludedRows = excludedOnceEver + excludedRecord + excludedScience
                + excludedParameters + excludedOutcomes + excludedScans + excludedKinds + excludedReaches;

            // The subject mirror is replaced on every pass (never merged): it is the committed
            // science at this clock, read lazily by ScienceSubjectPatch.
            subjectScienceMirror = subjectScience;
            subjectScienceMirrorClock = clockUT;

            if (credited.Count == 0 && recordCounts.Count == 0 && subjectScience.Count == 0
                && parameters.Count == 0 && outcomes.Count == 0 && scanRows.Count == 0
                && recordReaches.Count == 0)
            {
                ParsekLog.VerboseOnChange(Tag, "apply-none|" + why,
                    "none|" + excludedRows.ToString(IC),
                    $"Apply: no committed once-ever milestone or record row at or before clock={clockUT.ToString("F1", IC)} " +
                    $"(nor subject science, contract parameter, contract outcome or resource scan; reason={why}, " +
                    $"reFlySuppressedRows={excludedRows.ToString(IC)})");
                return 0;
            }

            var counts = new ReachCounts();
            var markedIds = new List<string>();
            var raisedIds = new List<string>();
            var reachIds = new List<string>();
            int parametersCompleted = 0;
            int contractsClosed = 0;
            int scansUnlocked = 0;
            string treeSkip = null;
            using (SuppressionGuard.ResourcesAndReplay())
            {
                if (credited.Count > 0 || recordCounts.Count > 0 || recordReaches.Count > 0)
                    MirrorProgressNodes(credited, creditingRows, walkKinds, recordCounts, recordReaches,
                        clockUT, ref counts, markedIds, raisedIds, reachIds, out treeSkip);
                if (parameters.Count > 0)
                    parametersCompleted = MirrorContractParameters(parameters, clockUT);
                // After the parameters: a contract closed here leaves the active list, and
                // its parameters with it.
                if (outcomes.Count > 0)
                    contractsClosed = MirrorContractOutcomes(outcomes, clockUT);
                if (scanRows.Count > 0)
                    scansUnlocked = MirrorResourceScans(scanRows, clockUT);
            }

            if (treeSkip != null)
            {
                ParsekLog.VerboseOnChange(Tag, "apply-skip|" + why, treeSkip,
                    $"Apply skipped the progress nodes: {treeSkip} (reason={why}, credited={credited.Count.ToString(IC)}, " +
                    $"recordNodes={recordCounts.Count.ToString(IC)})");
            }

            int notInTree = treeSkip != null
                ? 0
                : credited.Count - counts.Marked - counts.AlreadyComplete - counts.SkippedRecordNodes;
            string summary =
                $"marked={counts.Marked.ToString(IC)} alreadyComplete={counts.AlreadyComplete.ToString(IC)} " +
                $"credited={credited.Count.ToString(IC)} notInTree={notInTree.ToString(IC)} " +
                $"recordNodes={counts.SkippedRecordNodes.ToString(IC)} " +
                $"recordBandsRaised={counts.RecordBandsRaised.ToString(IC)} " +
                $"recordBandsAtOrAbove={counts.RecordBandsAtOrAbove.ToString(IC)} " +
                $"subjectsMirrored={subjectScience.Count.ToString(IC)} " +
                $"parameters={parameters.Count.ToString(IC)} parametersCompleted={parametersCompleted.ToString(IC)} " +
                $"contractOutcomes={outcomes.Count.ToString(IC)} contractsClosed={contractsClosed.ToString(IC)} " +
                $"scans={scanRows.Count.ToString(IC)} scansUnlocked={scansUnlocked.ToString(IC)} " +
                $"reFlySuppressedRows={excludedRows.ToString(IC)}" +
                (recordReaches.Count > 0
                    ? $" recordReaches={recordReaches.Count.ToString(IC)} " +
                      $"recordReachesRaised={counts.RecordReachesRaised.ToString(IC)} " +
                      $"recordReachesAtOrAbove={counts.RecordReachesAtOrAbove.ToString(IC)} " +
                      $"recordReachesSkipped={counts.RecordReachesSkipped.ToString(IC)}"
                    : "");
            if (counts.Marked > 0 || counts.ParentsReached > 0 || counts.RecordBandsRaised > 0
                || counts.RecordReachesRaised > 0 || parametersCompleted > 0 || contractsClosed > 0
                || scansUnlocked > 0)
            {
                ParsekLog.Info(Tag,
                    $"Apply: marked {counts.Marked.ToString(IC)} stock progress node(s) complete without " +
                    $"reward and raised {counts.RecordBandsRaised.ToString(IC)} record band(s) without reward, " +
                    $"completed {parametersCompleted.ToString(IC)} contract parameter(s) without reward, " +
                    $"closed {contractsClosed.ToString(IC)} contract(s) the committed timeline already ended " +
                    "without reward or penalty and " +
                    $"unlocked {scansUnlocked.ToString(IC)} resource scan(s), " +
                    $"the committed timeline credits them at or before clock={clockUT.ToString("F1", IC)} " +
                    $"(reason={why}; {summary}) " +
                    "ids=[" + KspStatePatcher.ComposeBoundedIdentitySample(markedIds, IdSampleCap) + "] " +
                    "records=[" + KspStatePatcher.ComposeBoundedIdentitySample(raisedIds, IdSampleCap) + "] " +
                    "unpaidRecordReaches=[" + KspStatePatcher.ComposeBoundedIdentitySample(reachIds, IdSampleCap) + "] " +
                    $"parentsReached={counts.ParentsReached.ToString(IC)}");
            }
            else
            {
                ParsekLog.VerboseOnChange(Tag, "apply-noop|" + why, summary,
                    $"Apply: nothing to mark at clock={clockUT.ToString("F1", IC)} (reason={why}; {summary})");
            }
            return counts.Marked + counts.RecordBandsRaised + counts.RecordReachesRaised
                + parametersCompleted + contractsClosed + scansUnlocked;
        }

        private static void MirrorProgressNodes(
            HashSet<string> credited, Dictionary<string, GameAction> creditingRows,
            Dictionary<string, MilestoneNodeDetails.NodeKinds> walkKinds,
            Dictionary<string, int> recordCounts,
            Dictionary<string, MilestonesModule.RecordReach> recordReaches, double clockUT,
            ref ReachCounts counts, List<string> markedIds, List<string> raisedIds, List<string> reachIds,
            out string skip)
        {
            ProgressTree tree = ReadProgressTree(out skip);
            if (tree == null)
                return;

            FieldInfo reachedField = typeof(ProgressNode).GetField("reached",
                BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo completeField = typeof(ProgressNode).GetField("complete",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (reachedField == null || completeField == null)
            {
                ParsekLog.Warn(Tag,
                    "Apply: could not find ProgressNode reached/complete fields via reflection " +
                    $"(reached={reachedField != null}, complete={completeField != null}) - stock may pay " +
                    "a world-first the committed timeline already credits");
                skip = "reflection-failed";
                return;
            }

            MarkCreditedNodes(tree, credited, reachedField, completeField, "", ref counts, markedIds,
                creditingRows, clockUT, walkKinds);
            RaiseCommittedRecordBands(tree, recordCounts, reachedField, completeField, "", ref counts, raisedIds);
            RaiseCommittedUnpaidReaches(tree, recordReaches, recordCounts, reachedField, completeField, "",
                ref counts, reachIds);
        }

        private static int MirrorContractParameters(List<CreditedContractParameter> parameters, double clockUT)
        {
            var seam = ContractParameterMirrorForTesting;
            if (seam != null)
                return seam(parameters, clockUT);
            return KspStatePatcher.MirrorCommittedContractParameters(parameters, clockUT);
        }

        private static int MirrorContractOutcomes(List<CommittedContractOutcome> outcomes, double clockUT)
        {
            var seam = ContractOutcomeMirrorForTesting;
            if (seam != null)
                return seam(outcomes, clockUT);
            return KspStatePatcher.MirrorCommittedContractOutcomes(outcomes, clockUT);
        }

        private static int MirrorResourceScans(List<GameAction> scanRows, double clockUT)
        {
            var seam = ResourceScanMirrorForTesting;
            if (seam != null)
                return seam(scanRows, clockUT);
            return KspStatePatcher.MirrorCommittedResourceScans(scanRows, clockUT);
        }

        /// <summary>Test seam: the pre-ledger record counts the live pass starts from (null
        /// reads the ledger's captured seed).</summary>
        internal static Func<IReadOnlyDictionary<string, int>> SeedRecordCountsProviderForTesting;

        private static IReadOnlyDictionary<string, int> ResolveSeedRecordCounts()
        {
            var seam = SeedRecordCountsProviderForTesting;
            if (seam != null)
                return seam();
            PreLedgerProgressSeed seed = Ledger.ProgressSeed;
            return seed != null && seed.Captured ? seed.RecordPaidCounts : null;
        }

        /// <summary>The live clock while it can be trusted (<see cref="ResolveClockUT"/>), else NaN.</summary>
        internal static double ResolveTrustedLiveClockUT(Func<double> liveClockUT)
        {
            return ResolveClockUT(null, ParsekScenario.IsOnLoadInProgress,
                RecordingStore.RewindUTAdjustmentPending, liveClockUT);
        }

        /// <summary>The id of the Re-Fly session being flown; null outside one.</summary>
        internal static string ActiveReFlySessionId()
        {
            var scenario = ParsekScenario.Instance;
            return ReferenceEquals(null, scenario) ? null : scenario.ActiveReFlySessionMarker?.SessionId;
        }

        internal static ICollection<string> ResolveSuppressedRecordingIds()
        {
            var seam = SuppressedRecordingIdsProviderForTesting;
            if (seam != null)
                return seam();
            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario))
                return null;
            var marker = scenario.ActiveReFlySessionMarker;
            if (marker == null)
                return null;
            var suppressed = EffectiveState.ComputeSessionSuppressedSubtree(marker);
            return suppressed as ICollection<string>
                ?? new HashSet<string>(suppressed, StringComparer.Ordinal);
        }

        private static ProgressTree ReadProgressTree(out string skipReason)
        {
            skipReason = null;
            var seam = ProgressTreeProviderForTesting;
            if (seam != null)
            {
                ProgressTree t = seam();
                if (t == null) skipReason = "test progress tree is null";
                return t;
            }
            if (ProgressTracking.Instance == null)
            {
                skipReason = "ProgressTracking.Instance is null";
                return null;
            }
            ProgressTree tree = ProgressTracking.Instance.achievementTree;
            if (tree == null)
                skipReason = "achievementTree is null";
            return tree;
        }
    }

    /// <summary>
    /// Runs <see cref="CommittedMilestoneReach.Apply"/> when the flight clock passes a
    /// committed row of any mirrored kind (<see cref="CommittedMilestoneReach.IsMirroredRow"/>:
    /// a once-ever milestone, a world-record threshold, subject science, a contract parameter,
    /// a contract's outcome, a resource scan). The flight scene's ledger clock cursor
    /// recalculates at the same crossing, but that recalculation's patch is deferred while a
    /// recorder lives (its deferred branch runs this same pass), so without this a world-first
    /// the committed timeline earned at UT 100 stays payable in stock for a flight that
    /// re-earns it at UT 120 at 1x. Per frame it costs a cached lookup and two comparisons; a
    /// backward clock only reseeds.
    /// <para>The first valid frame seeds. When a committed mirrored row already lies at or
    /// before that clock it also runs the pass once (reason <c>&lt;scene&gt;-clock-seed</c>),
    /// as soon as stock's contract list has loaded (a career game with no contract system yet
    /// keeps waiting; a sandbox or science game has none and runs at once,
    /// <see cref="KspStatePatcher.DecideContractMirrorSeedReadiness"/>; the wait lasts at most
    /// the scene, whose next instance builds a new cursor): a scene whose load deferred the patch ran
    /// no pass with a clock (the clock is not trusted inside OnLoad), so a contract the
    /// committed timeline already ended would otherwise stay Active in stock until the next
    /// crossing (todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK). The pass is add-only, so
    /// after a load that patched it changes nothing.</para>
    /// </summary>
    internal sealed class CommittedMilestoneClockCursor
    {
        internal const double BackwardEpsilonSeconds = 0.05;

        private readonly string reason;
        private readonly Func<double, double> nextRowUTAfter;
        private readonly Action<double, string> apply;
        private readonly Func<KspStatePatcher.ContractMirrorSeedReadiness> seedPassReadiness;

        /// <summary>A wait line repeats at most once per this many waiting frames.</summary>
        internal const int SeedWaitLogEveryFrames = 300;

        private KspStatePatcher.ContractMirrorSeedReadiness? lastWaitLogged;
        private int waitFrames;
        private int waitFramesAtLastLog;

        private double lastUT = double.NaN;
        private bool seedPassPending;
        private int cachedLedgerVersion = int.MinValue;
        private int cachedTombstoneVersion = int.MinValue;
        private double cachedAfterUT = double.NaN;
        private double cachedNextUT = double.PositiveInfinity;

        /// <param name="reasonPrefix">Scene tag, e.g. "flight" gives reason "flight-clock".</param>
        /// <param name="nextRowUTAfter">Test seam; defaults to the effective ledger, cached
        /// on the ledger and tombstone versions.</param>
        /// <param name="apply">Test seam; defaults to <see cref="CommittedMilestoneReach.Apply"/>
        /// over the effective ledger.</param>
        /// <param name="seedPassReadiness">Test seam; defaults to the live contract system
        /// (<see cref="KspStatePatcher.ReadContractMirrorSeedReadiness"/>).</param>
        internal CommittedMilestoneClockCursor(
            string reasonPrefix,
            Func<double, double> nextRowUTAfter = null,
            Action<double, string> apply = null,
            Func<KspStatePatcher.ContractMirrorSeedReadiness> seedPassReadiness = null)
        {
            reason = (string.IsNullOrEmpty(reasonPrefix) ? "scene" : reasonPrefix) + "-clock";
            this.nextRowUTAfter = nextRowUTAfter;
            this.apply = apply
                ?? ((ut, why) => CommittedMilestoneReach.Apply(EffectiveState.ComputeELS(), ut, why));
            this.seedPassReadiness = seedPassReadiness ?? KspStatePatcher.ReadContractMirrorSeedReadiness;
        }

        /// <summary>True while the seed pass waits for stock's contract list.</summary>
        internal bool SeedPassPending => seedPassPending;

        /// <summary>
        /// Advances the cursor to <paramref name="currentUT"/>. Returns true when the pass
        /// ran: the clock passed a committed mirrored row, or the scene's seed pass ran.
        /// </summary>
        internal bool Advance(double currentUT)
        {
            if (!CommittedMilestoneReach.IsRealClock(currentUT))
                return false;

            if (double.IsNaN(lastUT))
            {
                lastUT = currentUT;
                seedPassPending = GetNextRowUTAfter(double.NegativeInfinity) <= currentUT;
                return TryRunSeedPass(currentUT);
            }

            if (currentUT < lastUT - BackwardEpsilonSeconds)
            {
                lastUT = currentUT;
                seedPassPending = false;
                return false;
            }

            if (seedPassPending && TryRunSeedPass(currentUT))
                return true;

            double next = GetNextRowUTAfter(lastUT);
            if (currentUT < next)
                return false;

            ParsekLog.Verbose(CommittedMilestoneReach.Tag,
                $"Clock cursor ({reason}): clock {currentUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"passed a committed mirrored row at UT {next.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"(last={lastUT.ToString("F1", CultureInfo.InvariantCulture)})");
            apply(currentUT, reason);
            lastUT = currentUT;
            seedPassPending = false;
            return true;
        }

        private bool TryRunSeedPass(double currentUT)
        {
            if (!seedPassPending)
                return false;
            KspStatePatcher.ContractMirrorSeedReadiness readiness = seedPassReadiness();
            if (!KspStatePatcher.IsSeedReadinessRunnable(readiness))
            {
                waitFrames++;
                // Per cursor (one per scene): the first wait, a changed reason, then one line
                // per SeedWaitLogEveryFrames waiting frames.
                if (lastWaitLogged != readiness || waitFrames - waitFramesAtLastLog >= SeedWaitLogEveryFrames)
                {
                    lastWaitLogged = readiness;
                    waitFramesAtLastLog = waitFrames;
                    ParsekLog.Verbose(CommittedMilestoneReach.Tag,
                        $"Clock cursor ({reason}): scene starts at clock " +
                        $"{currentUT.ToString("F1", CultureInfo.InvariantCulture)} past a committed mirrored row - " +
                        $"the seed pass waits for stock's contract list to load (readiness={readiness}, " +
                        $"waitFrames={waitFrames.ToString(CultureInfo.InvariantCulture)})");
                }
                return false;
            }
            seedPassPending = false;
            ParsekLog.Verbose(CommittedMilestoneReach.Tag,
                $"Clock cursor ({reason}): scene starts at clock " +
                $"{currentUT.ToString("F1", CultureInfo.InvariantCulture)} past a committed mirrored row - " +
                $"running the seed pass once (readiness={readiness}, " +
                $"waitFrames={waitFrames.ToString(CultureInfo.InvariantCulture)})");
            apply(currentUT, reason + "-seed");
            lastUT = currentUT;
            return true;
        }

        private double GetNextRowUTAfter(double afterUT)
        {
            if (nextRowUTAfter != null)
                return nextRowUTAfter(afterUT);

            int ledgerVersion = Ledger.StateVersion;
            var scenario = ParsekScenario.Instance;
            int tombstoneVersion = ReferenceEquals(null, scenario) ? 0 : scenario.TombstoneStateVersion;
            if (ledgerVersion != cachedLedgerVersion || tombstoneVersion != cachedTombstoneVersion
                || !(afterUT == cachedAfterUT))
            {
                cachedLedgerVersion = ledgerVersion;
                cachedTombstoneVersion = tombstoneVersion;
                cachedAfterUT = afterUT;
                cachedNextUT = CommittedMilestoneReach.NextRowUTAfter(EffectiveState.ComputeELS(), afterUT);
            }
            return cachedNextUT;
        }
    }
}
