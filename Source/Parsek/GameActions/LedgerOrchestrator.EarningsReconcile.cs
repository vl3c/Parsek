using System;
using System.Collections.Generic;
using System.Globalization;
using KscActionExpectation = Parsek.KscActionExpectationClassifier.KscActionExpectation;

namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        /// <summary>
        /// Pure reconciliation: sums dropped FundsChanged/ReputationChanged/ScienceChanged
        /// deltas against effective emitted FundsEarning/FundsSpending/ReputationEarning/
        /// ReputationPenalty/ScienceEarning/ScienceSpending actions in the same UT window
        /// and logs WARN on mismatch beyond tolerance. When <paramref name="recordingId"/>
        /// is supplied, only events tagged to that recording contribute to the store-side
        /// delta. Internal static for testability.
        /// <para>
        /// Note: vesselCost and science actions are already merged into <paramref name="newActions"/>
        /// by <see cref="OnRecordingCommitted"/> before this runs, so they are summed implicitly
        /// through the single <c>newActions</c> walk and do not need separate parameters.
        /// </para>
        /// <para>
        /// #440B: this method must run AFTER <see cref="RecalculateAndPatch"/> populates
        /// derived fields on the seeded actions. The switch reads post-walk values --
        /// TransformedFundsReward / TransformedScienceReward / EffectiveRep / EffectiveScience
        /// -- matching the rewind-path <see cref="ReconcilePostWalk"/> hook. Calling this
        /// before the walk reads zero for every derived field and warns spuriously on
        /// every contract. The Effective-gated cases (ContractComplete, MilestoneAchievement,
        /// ScienceEarning, FundsEarning) mirror the module-side skip on duplicates.
        /// </para>
        /// <para><b>Two row kinds the commit's new rows do not carry as-is.</b> The
        /// strategy door writes its rows straight through <c>Ledger.AddAction</c> from
        /// <see cref="OnStrategyCurrencyConversion"/>, so they are never in
        /// <c>newActions</c>, while the award they divert from (a contract reward diverted
        /// by Appreciation Campaign, a milestone scaled by Leadership Initiative) is
        /// captured as the NET pool move; the in-scope, in-window ones are folded in
        /// (<see cref="AppendInWindowStrategyConversionRows"/>). And a reputation row
        /// inside the reputation seed has its <c>EffectiveRep</c> zeroed by the walk (the
        /// seed already holds it) while its event is still on the store side, so its
        /// emitted leg is the amount stock moved the pool by
        /// (<see cref="EstimateInsideSeedRowRep"/>). Neither changes a ledger value.</para>
        /// </summary>
        internal static void ReconcileEarningsWindow(
            IReadOnlyList<GameStateEvent> events,
            List<GameAction> newActions,
            double startUT, double endUT,
            string recordingId = null)
        {
            WarnOnEarningsWindowMismatches(MeasureEarningsWindow(events, newActions, startUT, endUT, recordingId));
        }

        /// <summary>The two sides of <see cref="ReconcileEarningsWindow"/> for one recording, not yet
        /// compared; null when no resource is tracked.</summary>
        private static EarningsWindowCheck MeasureEarningsWindow(
            IReadOnlyList<GameStateEvent> events,
            List<GameAction> newActions,
            double startUT, double endUT,
            string recordingId)
        {
            PostWalkActionReconciler.GetResourceTrackingAvailability(
                out bool fundsTracked,
                out bool scienceTracked,
                out bool repTracked);
            if (!fundsTracked && !scienceTracked && !repTracked)
            {
                PostWalkActionReconciler.LogReconcileSkippedOnce("earnings-window", "Earnings reconcile",
                    fundsTracked, scienceTracked, repTracked);
                return null;
            }

            // [ERS-exempt] The ledger slice is read raw on purpose: the question this
            // answers is "does a KerbalDeath row for this recording exist ANYWHERE in the
            // ledger", including one an effective-state walk would hide, because the
            // VesselLoss event it is a copy of is equally still in the store.
            var ledgerActions = Ledger.Actions;

            var storeDeltas = ComputeEarningsWindowStoreDeltas(
                events,
                startUT,
                endUT,
                recordingId,
                newActions,
                ledgerActions);
            LogEarningsWindowScopeSkipped(storeDeltas, startUT, endUT, recordingId);

            var emittedDeltas = ComputeEarningsWindowEmittedDeltas(
                newActions, events, ledgerActions, startUT, endUT, recordingId);
            LogEarningsWindowKerbalDeathPairing(
                storeDeltas, emittedDeltas, startUT, endUT, recordingId);
            LogEarningsWindowBlindSpotFolds(emittedDeltas, startUT, endUT, recordingId);
            LogEarningsWindowUnobservableRepLegs(emittedDeltas, startUT, endUT, recordingId);

            if (scienceTracked)
            {
                storeDeltas.DroppedSciDelta = SumCommitWindowScienceDelta(
                    events,
                    emittedDeltas.EffectiveScienceActions,
                    startUT,
                    endUT,
                    recordingId,
                    storeDeltas.WindowScopedSciDelta);
            }

            FoldAlreadyFiledScienceRows(
                ref emittedDeltas, newActions, events, ledgerActions, startUT, endUT, recordingId);

            LogEarningsWindowActionSummary(emittedDeltas, startUT, endUT);
            return new EarningsWindowCheck
            {
                Events = events,
                RecordingId = recordingId,
                StartUT = startUT,
                EndUT = endUT,
                Store = storeDeltas,
                Emitted = emittedDeltas,
                FundsOff = fundsTracked ? OffBy(storeDeltas.DroppedFundsDelta - emittedDeltas.EmittedFundsDelta, EarningsWindowFundsTolerance) : 0.0,
                RepOff = repTracked ? OffBy(storeDeltas.DroppedRepDelta - emittedDeltas.EmittedRepDelta, EarningsWindowRepTolerance) : 0.0,
                SciOff = scienceTracked ? OffBy(storeDeltas.DroppedSciDelta - emittedDeltas.EmittedSciDelta, EarningsWindowSciTolerance) : 0.0,
            };
        }

        private const double EarningsWindowFundsTolerance = 1.0; // rounding
        private const double EarningsWindowSciTolerance = 0.1f;

        private static double OffBy(double difference, double tolerance)
            => Math.Abs(difference) > tolerance ? difference : 0.0;

        /// <summary>One recording's side by side of what stock paid and what the ledger credits.
        /// The <c>*Off</c> values are the differences past the tolerance, 0 when the sides agree.</summary>
        private sealed class EarningsWindowCheck
        {
            public IReadOnlyList<GameStateEvent> Events;
            public string RecordingId;
            public double StartUT, EndUT;
            public EarningsWindowStoreDeltas Store;
            public EarningsWindowEmittedDeltas Emitted;
            public double FundsOff, RepOff, SciOff;
        }

        /// <summary>
        /// The post-walk check of a tree commit's recordings. An optimizer cut can fall inside one
        /// merged pay event: <see cref="GameStateStore.AddEvent"/> merges the payouts of one reason
        /// within <see cref="GameStateStore.ResourceCoalesceEpsilon"/> under the first one's time, so
        /// the event stays with the piece before the cut while the later award, and with it its
        /// money (a row carries its own reward), belongs to the piece after it. The two pieces are
        /// then off by the same amount in opposite directions; that is no missing earning. Everything
        /// else still warns.
        /// </summary>
        private static void ReconcileTreeEarningsWindows(List<FiledRecordingCommit> filedCommits)
        {
            var checks = new List<EarningsWindowCheck>(filedCommits.Count);
            foreach (FiledRecordingCommit filed in filedCommits)
            {
                EarningsWindowCheck check = MeasureEarningsWindow(
                    filed.Events, filed.Actions, filed.StartUT, filed.EndUT, filed.RecordingId);
                if (check != null)
                    checks.Add(check);
            }
            foreach (EarningsWindowCheck before in checks)
                foreach (EarningsWindowCheck after in checks)
                    if (before != after && before.EndUT == after.StartUT)
                    {
                        SettlePayAcrossCut(before, after, GameStateEventType.FundsChanged, ref before.FundsOff, ref after.FundsOff, EarningsWindowFundsTolerance);
                        SettlePayAcrossCut(before, after, GameStateEventType.ReputationChanged, ref before.RepOff, ref after.RepOff, EarningsWindowRepTolerance);
                        SettlePayAcrossCut(before, after, GameStateEventType.ScienceChanged, ref before.SciOff, ref after.SciOff, EarningsWindowSciTolerance);
                    }
            foreach (EarningsWindowCheck check in checks)
                WarnOnEarningsWindowMismatches(check);
        }

        // The pay lies on the piece before the cut, its award on the one after it.
        private static void SettlePayAcrossCut(
            EarningsWindowCheck before, EarningsWindowCheck after, GameStateEventType pool,
            ref double beforeOff, ref double afterOff, double tolerance)
        {
            if (beforeOff == 0.0 || afterOff == 0.0 || Math.Abs(beforeOff + afterOff) > tolerance)
                return;
            double cutUT = before.EndUT;
            bool payAtTheCut = false;
            for (int i = 0; before.Events != null && i < before.Events.Count && !payAtTheCut; i++)
            {
                GameStateEvent e = before.Events[i];
                payAtTheCut = e.eventType == pool && e.ut < cutUT
                    && cutUT - e.ut <= GameStateStore.ResourceCoalesceEpsilon
                    && string.Equals(e.recordingId ?? "", before.RecordingId ?? "", StringComparison.Ordinal);
            }
            if (!payAtTheCut)
                return;
            ParsekLog.Verbose(Tag,
                $"Earnings reconciliation ({pool}): {beforeOff.ToString("R", CultureInfo.InvariantCulture)} paid just before the cut at " +
                $"{cutUT.ToString("R", CultureInfo.InvariantCulture)} belongs to an award after it: '{before.RecordingId}' and " +
                $"'{after.RecordingId}' agree together");
            beforeOff = afterOff = 0.0;
        }

        /// <summary>
        /// Adds to the emitted science of <see cref="ReconcileEarningsWindow"/> the science
        /// rows an EARLIER commit of this recording already put in the ledger. A flight that
        /// goes on from a committed recording commits that recording again: its captured
        /// science events are still in the store, while this commit files no row for them.
        /// A row is folded only when it names this recording and one of the store side's own
        /// events (in scope, in the window) is its credit
        /// (<see cref="IsScienceEventOfRow"/>). The row brings the amount the walk credited,
        /// never the event's: an event with no row, and a row that disagrees with its event,
        /// still warn. The rows stay out of <c>EffectiveScienceActions</c>, whose windows
        /// widen the store side.
        /// </summary>
        private static void FoldAlreadyFiledScienceRows(
            ref EarningsWindowEmittedDeltas deltas,
            IReadOnlyList<GameAction> newActions,
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> ledgerActions,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId) || events == null || ledgerActions == null)
                return;

            int folded = 0;
            double foldedScience = 0.0;
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                var row = ledgerActions[i];
                if (row == null
                    || (row.Type != GameActionType.ScienceEarning
                        && row.Type != GameActionType.ScienceLabEarning)
                    || !string.Equals(row.RecordingId, recordingId, StringComparison.Ordinal)
                    || IsSameRowIn(newActions, row))
                    continue;

                bool paired = false;
                for (int j = 0; j < events.Count && !paired; j++)
                {
                    var e = events[j];
                    // The store side's window rule: an event in this recording's scope counts
                    // past endUT too (ComputeEarningsWindowStoreDeltas).
                    paired = e.ut >= startUT
                        && EventMatchesRecordingScope(e, recordingId)
                        && IsScienceEventOfRow(e, row);
                }
                if (!paired) continue;

                double before = deltas.EmittedSciDelta;
                deltas.EmittedSciDelta += row.Type == GameActionType.ScienceEarning
                    ? row.EffectiveScience
                    : row.ScienceAwarded;
                if (row.HasTakeBack)
                    deltas.EmittedSciDelta += row.TakeBackScience;
                foldedScience += deltas.EmittedSciDelta - before;
                folded++;
            }

            if (folded > 0)
                ParsekLog.Verbose(Tag,
                    $"ReconcileEarningsWindow: counted {folded.ToString(CultureInfo.InvariantCulture)} science row(s) " +
                    $"totalling {PostWalkActionReconciler.FormatFixed1(foldedScience)} that an earlier commit of this " +
                    $"recording filed (scope='{recordingId}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)}," +
                    $"{PostWalkActionReconciler.FormatFixed1(endUT)}])");
        }

        /// <summary>
        /// True when <paramref name="evt"/> is the pool credit science row
        /// <paramref name="row"/> was filed for: a ScienceChanged capture with the row's
        /// reason, at the row's moment (stock pays the pool and names the subject in one
        /// call). One recovery event can be the credit of several rows. The amount is not
        /// part of the match. Pure.
        /// </summary>
        internal static bool IsScienceEventOfRow(GameStateEvent evt, GameAction row)
        {
            return row != null
                && evt.eventType == GameStateEventType.ScienceChanged
                && Math.Abs(evt.ut - row.UT) <= PostWalkActionReconciler.PostWalkReconcileEpsilonSeconds
                && string.Equals(
                    evt.key ?? "",
                    PostWalkActionReconciler.GetScienceChangedReasonKey(row),
                    StringComparison.Ordinal);
        }

        private struct EarningsWindowStoreDeltas
        {
            public double DroppedFundsDelta;
            public double DroppedRepDelta;
            public double DroppedSciDelta;
            public double WindowScopedSciDelta;
            public int ScopeSkipped;
            public int KerbalDeathPairedSkipped;
        }

        internal struct EarningsWindowEmittedDeltas
        {
            public double EmittedFundsDelta;
            public double EmittedRepDelta;
            public double EmittedSciDelta;
            // Assigned once by ComputeEarningsWindowEmittedDeltas and treated read-only after return.
            public List<GameAction> EffectiveScienceActions;
            public int ContractAcceptCount;
            public int FacilityUpgradeCount;
            public int FacilityRepairCount;
            public int KerbalDeathPairedSkipped;
            public int InsideSeedRepRowsCounted;
            public int StrategyConversionRowsFolded;
            /// <summary>Rows whose take-back (what stock paid on top of the walk's credit,
            /// design 3.15 step 5) was added to the emitted side.</summary>
            public int TakeBackRowsFolded;
            /// <summary>Reputation legs left off the emitted side because
            /// <see cref="GameStateRecorder"/> captures no event for a change that small
            /// and the store side holds none for them
            /// (<see cref="IsUnobservableWindowRepLeg"/>), and their summed amount.</summary>
            public int UnobservableRepLegsSkipped;
            public double UnobservableRepSkipped;
            /// <summary>The causes (<c>Type|Key</c>, <see cref="ConversionCause.KeyOf"/>)
            /// whose reputation leg was left off as unobservable. A strategy conversion leg
            /// that names one of them as its cause took its share out of that same unrecorded
            /// change, so its reputation leg is left off with it
            /// (<see cref="IsConversionLegOfUnobservedCause"/>).</summary>
            public HashSet<string> UnobservedRepCauses;
            /// <summary>How many of <see cref="UnobservableRepLegsSkipped"/> were such
            /// conversion legs.</summary>
            public int UnobservedCauseConversionLegsSkipped;
        }

        private static EarningsWindowStoreDeltas ComputeEarningsWindowStoreDeltas(
            IReadOnlyList<GameStateEvent> events,
            double startUT,
            double endUT,
            string recordingId,
            IReadOnlyList<GameAction> emittedActions,
            IReadOnlyList<GameAction> ledgerActions)
        {
            var deltas = new EarningsWindowStoreDeltas();
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    var e = events[i];
                    bool scoped = EventMatchesRecordingScope(e, recordingId);

                    // BUG-A: mirror ConvertEvents' tag-ownership window rule. An event
                    // tagged to the committing recording is summed even past endUT, so
                    // the store-side delta stays comparable to the emitted-side actions,
                    // which now include those late tagged captures (e.g. Mun milestone
                    // rewards earned after an on-rails warp). Without this the reconciler
                    // would fire a false "missing earning channel" WARN on exactly the
                    // scenario the converters were fixed to handle. The lower bound and
                    // cross-recording scope filtering are unchanged.
                    bool ownedByTag = !string.IsNullOrEmpty(recordingId) && scoped;
                    if (e.ut < startUT || (e.ut > endUT && !ownedByTag)) continue;
                    if (!scoped)
                    {
                        deltas.ScopeSkipped++;
                        continue;
                    }
                    if (IsKerbalDeathPairedVesselLossEvent(e, emittedActions, ledgerActions))
                    {
                        // Reconciled BY CONSTRUCTION, so neither side counts it. The
                        // ReputationPenalty(KerbalDeath) row IS a copy of this event
                        // (CreateKerbalDeathRepPenaltyActions reads its UT and its
                        // magnitude off it), and on a RE-commit of the same recording the
                        // row is dropped by DeduplicateAgainstLedger because the ledger
                        // already holds it - leaving the event on the store side with
                        // nothing to face it, which is the -10 vs 0 WARN this excludes.
                        // An event with NO paired row anywhere (the producer refused: no
                        // dead crew) is NOT excluded and still WARNs, and neither is one
                        // whose row disagrees in magnitude - "by construction" is a claim
                        // about one measurement, so the numbers have to match.
                        deltas.KerbalDeathPairedSkipped++;
                        continue;
                    }
                    switch (e.eventType)
                    {
                        case GameStateEventType.FundsChanged:
                            deltas.DroppedFundsDelta += (e.valueAfter - e.valueBefore);
                            break;
                        case GameStateEventType.ReputationChanged:
                            deltas.DroppedRepDelta += (e.valueAfter - e.valueBefore);
                            break;
                        case GameStateEventType.ScienceChanged:
                            deltas.WindowScopedSciDelta += (e.valueAfter - e.valueBefore);
                            break;
                    }
                }
            }

            return deltas;
        }

        private static void LogEarningsWindowScopeSkipped(
            EarningsWindowStoreDeltas storeDeltas,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (storeDeltas.ScopeSkipped > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ReconcileEarningsWindow: skipped {storeDeltas.ScopeSkipped} event(s) tagged to other recordings " +
                    $"(scope='{recordingId}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}])");
            }
        }

        /// <summary>
        /// True for a <see cref="GameActionType.ReputationPenalty"/> row written by
        /// <see cref="CreateKerbalDeathRepPenaltyActions"/>. Pure.
        /// </summary>
        internal static bool IsKerbalDeathRepPenaltyRow(GameAction a)
        {
            return a != null
                && a.Type == GameActionType.ReputationPenalty
                && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath;
        }

        /// <summary>
        /// True when <paramref name="actions"/> holds a kerbal-death reputation penalty
        /// row scoped to <paramref name="recordingId"/> AND carrying
        /// <paramref name="appliedMagnitude"/> within
        /// <see cref="EarningsWindowRepTolerance"/>. Pure; an empty id never matches.
        /// <para>
        /// THE MAGNITUDE IS PART OF THE IDENTITY. The producer copies the VesselLoss
        /// event's own magnitude onto the row, so an agreeing pair is one measurement
        /// seen twice and excluding both sides is exact. A row that does NOT agree is a
        /// different quantity - a producer defect, a hand-edited ledger, a second loss
        /// under the same tag - and a shape-only match would have silently cancelled
        /// exactly the discrepancy this reconciliation exists to surface.
        /// </para>
        /// </summary>
        internal static bool HasKerbalDeathRepPenaltyRowForRecording(
            IReadOnlyList<GameAction> actions, string recordingId, double appliedMagnitude)
        {
            if (actions == null || string.IsNullOrEmpty(recordingId)) return false;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (!IsKerbalDeathRepPenaltyRow(a)) continue;
                if (!string.Equals(a.RecordingId ?? "", recordingId, StringComparison.Ordinal))
                    continue;
                if (Math.Abs(a.NominalPenalty - appliedMagnitude) > EarningsWindowRepTolerance)
                    continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The mirror of <see cref="HasKerbalDeathRepPenaltyRowForRecording"/> read from
        /// the ROW's side: true when <paramref name="events"/> holds the recording-scoped
        /// VesselLoss capture this kerbal-death penalty row was copied from, magnitudes
        /// agreeing within <see cref="EarningsWindowRepTolerance"/>. Only such a row is
        /// excluded from the emitted side of <see cref="ReconcileEarningsWindow"/>; a
        /// magnitude-drifted one stays counted so the pair it does not form still WARNs.
        /// Pure.
        /// </summary>
        internal static bool IsMagnitudePairedKerbalDeathRepPenaltyRow(
            GameAction row, IReadOnlyList<GameStateEvent> events)
        {
            if (!IsKerbalDeathRepPenaltyRow(row)) return false;
            string tag = row.RecordingId ?? "";
            if (string.IsNullOrEmpty(tag)) return false;
            if (events == null) return false;

            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (!KerbalDeathRepPenalty.IsRecordingScopedVesselLoss(e, tag)) continue;
                double applied = e.valueBefore - e.valueAfter;
                if (Math.Abs(row.NominalPenalty - applied) > EarningsWindowRepTolerance)
                    continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="evt"/> is the recording-scoped VesselLoss reputation
        /// capture that a kerbal-death <see cref="GameActionType.ReputationPenalty"/> row
        /// was copied from, with that row present either in the commit's emitted list
        /// (first commit) or already in the ledger (re-commit, where
        /// <see cref="DeduplicateAgainstLedger"/> removes the fresh candidate). Such a
        /// pair reconciles by construction and is excluded from both sides of
        /// <see cref="ReconcileEarningsWindow"/>. An unpaired VesselLoss event - the
        /// producer refused because no crew died - returns false and still counts, so the
        /// "missing earning channel" WARN it deserves still fires. So does an event whose
        /// magnitude and row's magnitude DISAGREE: the two are then not one measurement
        /// seen twice, and both sides keep counting. Pure.
        /// </summary>
        internal static bool IsKerbalDeathPairedVesselLossEvent(
            GameStateEvent evt,
            IReadOnlyList<GameAction> emittedActions,
            IReadOnlyList<GameAction> ledgerActions)
        {
            string tag = evt.recordingId ?? "";
            if (string.IsNullOrEmpty(tag)) return false;
            // Same predicate the producer selects candidates with, so the two cannot drift:
            // ReputationChanged + VesselLoss key + exact tag + a positive drop.
            if (!KerbalDeathRepPenalty.IsRecordingScopedVesselLoss(evt, tag)) return false;
            double applied = evt.valueBefore - evt.valueAfter;
            return HasKerbalDeathRepPenaltyRowForRecording(emittedActions, tag, applied)
                || HasKerbalDeathRepPenaltyRowForRecording(ledgerActions, tag, applied);
        }

        private static void LogEarningsWindowKerbalDeathPairing(
            EarningsWindowStoreDeltas storeDeltas,
            EarningsWindowEmittedDeltas emittedDeltas,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (storeDeltas.KerbalDeathPairedSkipped == 0
                && emittedDeltas.KerbalDeathPairedSkipped == 0)
            {
                return;
            }

            ParsekLog.Verbose(Tag,
                $"ReconcileEarningsWindow: excluded {storeDeltas.KerbalDeathPairedSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"paired VesselLoss event(s) and {emittedDeltas.KerbalDeathPairedSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"KerbalDeath penalty row(s) from the rep comparison (self-paired by construction) " +
                $"(scope='{recordingId ?? "(none)"}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}])");
        }

        private static EarningsWindowEmittedDeltas ComputeEarningsWindowEmittedDeltas(
            List<GameAction> newActions,
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> ledgerActions,
            double startUT,
            double endUT,
            string recordingId)
        {
            var deltas = new EarningsWindowEmittedDeltas
            {
                EffectiveScienceActions = new List<GameAction>()
            };

            // newActions already contains vesselCostActions + scienceActions (merged by
            // OnRecordingCommitted before this runs). The strategy conversion door files
            // its rows straight into the ledger, never into newActions, so the in-window
            // ones that share the store side's scope are folded in after them: the store
            // event they divert from is NET of them.
            var walk = new List<GameAction>();
            if (newActions != null)
                walk.AddRange(newActions);
            int folded = AppendInWindowStrategyConversionRows(
                walk, newActions, ledgerActions, startUT, endUT, recordingId, events,
                out int unseenAwardRowsSkipped);
            deltas.StrategyConversionRowsFolded = folded;
            if (unseenAwardRowsSkipped > 0)
                ParsekLog.Verbose(Tag,
                    $"ReconcileEarningsWindow: left {unseenAwardRowsSkipped.ToString(CultureInfo.InvariantCulture)} " +
                    $"strategy conversion row(s) off the emitted side: neither the store side nor this commit's rows " +
                    $"hold the award they divert from (an earlier commit converted and pruned it) " +
                    $"(scope='{recordingId ?? "(none)"}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}])");
            IReadOnlyDictionary<string, double> repTakeBackDeltas = reputationModule?.GetTakeBackDeltas();

            // A conversion leg is read after every other row, so the cause it names has
            // already been judged when it is (see UnobservedRepCauses).
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < walk.Count; i++)
                {
                    var a = walk[i];
                    if (a == null) continue;
                    if (ConversionLegBinding.IsCausedLeg(a) != (pass == 1)) continue;
                    AccumulateEmittedEarningsRow(
                        ref deltas, a, events, startUT, endUT, recordingId, repTakeBackDeltas);
                }
            }

            return deltas;
        }

        /// <summary>
        /// One row of <see cref="ComputeEarningsWindowEmittedDeltas"/>: add what the row
        /// emitted to the funds, reputation and science totals (a row inside the reputation
        /// seed counts the amount stock moved the pool by) and to the per-type counters.
        /// A row with a take-back (<see cref="GameAction.HasTakeBack"/>: stock paid it on top
        /// of what the walk credits, a repeat of an identity the ledger already credited) adds
        /// that payment too, effective or not, because the store side sums stock's captured
        /// payment while the take-back that reverses it is a later pool patch outside the
        /// window (<see cref="AddTakeBackLegs"/>).
        /// </summary>
        internal static void AccumulateEmittedEarningsRow(
            ref EarningsWindowEmittedDeltas deltas,
            GameAction a,
            IReadOnlyList<GameStateEvent> events,
            double startUT,
            double endUT,
            string recordingId,
            IReadOnlyDictionary<string, double> repTakeBackDeltas = null)
        {
            AddTakeBackLegs(ref deltas, a, repTakeBackDeltas);
            // A reputation row inside the reputation seed is already in the seed
            // value, so the walk zeroes its EffectiveRep; the store still sees
            // its event. Count the amount stock moved the pool by instead.
            bool insideSeedRep = ReputationSeedMembership.ShouldSkipAsInsideSeed(
                a.Type, a.InsideReputationSeed);
            float repLeg = insideSeedRep
                ? EstimateInsideSeedRowRep(a, events, startUT, endUT, recordingId)
                : a.EffectiveRep;
            if (insideSeedRep) deltas.InsideSeedRepRowsCounted++;
            switch (a.Type)
            {
                case GameActionType.FundsEarning:
                    // #440B: preemptive parity with FundsModule, which skips
                    // crediting when !Effective. No TransformedFundsAwarded
                    // exists today; read raw FundsAwarded.
                    if (!a.Effective) break;
                    // A refund counted once (RecoveredPartId): AddTakeBackLegs adds back the part
                    // stock paid that the walk left out.
                    deltas.EmittedFundsDelta += a.RecoveredPartId != 0u
                        ? a.FundsAwarded - a.TakeBackFunds : a.FundsAwarded;
                    break;
                case GameActionType.FundsSpending:
                    deltas.EmittedFundsDelta -= a.FundsSpent;
                    break;
                case GameActionType.ReputationEarning:
                    // #440B: EffectiveRep is curve-applied by ReputationModule
                    // (ApplyReputationCurve). Mirrors ReconcilePostWalk.
                    AddEmittedRepLeg(ref deltas, a, repLeg, events, recordingId);
                    break;
                case GameActionType.ReputationPenalty:
                    // The kerbal-death leg is excluded on BOTH sides (see
                    // ComputeEarningsWindowStoreDeltas): the row is a copy of the
                    // VesselLoss event, so counting it here while a re-commit
                    // drops the row would make first commit and re-commit
                    // disagree. Every other penalty source stays - and so does a
                    // kerbal-death row whose magnitude does NOT agree with the
                    // event it claims to copy, because that pair does not cancel
                    // and the discrepancy is exactly what this walk is for.
                    if (IsMagnitudePairedKerbalDeathRepPenaltyRow(a, events))
                    {
                        deltas.KerbalDeathPairedSkipped++;
                        break;
                    }
                    // #440B: EffectiveRep is signed negative for penalties
                    // (ReputationModule.ProcessContractPenaltyRep). No unary minus.
                    AddEmittedRepLeg(ref deltas, a, repLeg, events, recordingId);
                    break;
                case GameActionType.ContractComplete:
                // A parameter's own reward is the other half of the ContractReward
                // store deltas; same fields, same gate.
                case GameActionType.ContractParameterComplete:
                    // #440B: read post-walk Transformed* / EffectiveRep. Gate on
                    // Effective to skip duplicate completions (module skips credit).
                    if (!a.Effective) break;
                    deltas.EmittedFundsDelta += a.TransformedFundsReward;
                    AddEmittedRepLeg(ref deltas, a, repLeg, events, recordingId);
                    deltas.EmittedSciDelta += a.TransformedScienceReward;
                    break;
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    // #440B: funds penalty has no transform today; keep raw.
                    // Rep penalty: EffectiveRep is already signed negative.
                    // Gate on Effective: a fail / cancel of an already-resolved
                    // contract charges nothing (ContractsModule).
                    if (!a.Effective) break;
                    deltas.EmittedFundsDelta -= a.FundsPenalty;
                    AddEmittedRepLeg(ref deltas, a, repLeg, events, recordingId);
                    break;
                case GameActionType.ContractAccept:
                    // #438 gap #1: without this case the advance payment's
                    // FundsChanged(ContractAdvance) delta had no emitted-side
                    // counterpart and every accepted contract whose UT fell
                    // inside a commit window produced a spurious funds WARN.
                    deltas.EmittedFundsDelta += a.HasAcceptFee ? -a.AcceptFeeCharged : a.AdvanceFunds;
                    deltas.ContractAcceptCount++;
                    break;
                case GameActionType.FacilityUpgrade:
                    // #438 gap #6: symmetric to the KSC-side ReconcileKscAction
                    // path -- a facility spend inside a recording's commit window
                    // must subtract from the emitted delta to match the store's
                    // negative FundsChanged.
                    deltas.EmittedFundsDelta -= a.FacilityCost;
                    deltas.FacilityUpgradeCount++;
                    break;
                case GameActionType.FacilityRepair:
                    // A repair of a building the walk already has intact is free
                    // (FundsModule.ShouldChargeFacilityRepair).
                    if (!a.Effective) break;
                    deltas.EmittedFundsDelta -= a.FacilityCost;
                    deltas.FacilityRepairCount++;
                    break;
                case GameActionType.MilestoneAchievement:
                    // #440B: rep leg reads EffectiveRep (curve-applied). Funds/Sci
                    // legs keep raw MilestoneFundsAwarded / MilestoneScienceAwarded
                    // (no transform today). Gate on Effective for duplicate milestones.
                    // A partly credited world-record row emits only its new
                    // thresholds' share, like a zeroed duplicate emits nothing.
                    if (!a.Effective) break;
                    deltas.EmittedFundsDelta += a.CreditedMilestoneFunds;
                    AddEmittedRepLeg(ref deltas, a, repLeg, events, recordingId);
                    deltas.EmittedSciDelta += a.CreditedMilestoneScience;
                    break;
                case GameActionType.ScienceEarning:
                    // #440B: EffectiveScience is post-subject-cap (ScienceModule).
                    // At cap, EffectiveScience=0 while ScienceAwarded != 0 --
                    // this silences a false-positive WARN on capped subjects.
                    if (!a.Effective) break;
                    deltas.EmittedSciDelta += a.EffectiveScience;
                    deltas.EffectiveScienceActions.Add(a);
                    break;
                case GameActionType.ScienceSpending:
                    deltas.EmittedSciDelta -= a.Cost;
                    break;
                case GameActionType.StrategyScienceDebit:
                    // ComputeEarningsWindowStoreDeltas sums every in-window
                    // ScienceChanged delta that passes its RECORDING-SCOPE filter
                    // (EventMatchesRecordingScope) regardless of the event's
                    // reason key, so without this emitted-side arm a currency
                    // exchange landing inside a flight commit window fires a false
                    // "missing earning channel" science WARN.
                    // A mod's award correction has no event on the store side.
                    if (a.AwardCorrection) break;
                    deltas.EmittedSciDelta -= a.Cost;
                    break;
                case GameActionType.StrategyScienceCredit:
                    // Mirror of the debit arm above for the OUTPUT direction.
                    // (Query-family rows are written UNTAGGED and land in the
                    // ledger immediately rather than in a commit's newActions,
                    // so this arm bites only if a future producer ever emits a
                    // tagged one - it is here so the type is never silently
                    // absent from the emitted side.)
                    if (a.AwardCorrection) break;
                    deltas.EmittedSciDelta += a.ScienceAwarded;
                    break;
                case GameActionType.ScienceLabEarning:
                    // The lab's subject-less credit: its ScienceChanged
                    // (ScienceTransmission / VesselRecovery) is on the store side,
                    // and before this row existed it fired the "missing earning
                    // channel" WARN on every lab transmission.
                    // A payout counted once (LabPartId): as a refund above.
                    deltas.EmittedSciDelta += a.LabPartId != 0u
                        ? a.ScienceAwarded - a.TakeBackScience : a.ScienceAwarded;
                    break;
            }
        }

        /// <summary>
        /// Adds one row's reputation leg to the emitted side, unless the leg is one
        /// <see cref="GameStateRecorder"/> never records (<see cref="IsUnobservableWindowRepLeg"/>):
        /// the store side then holds no event for it, so counting it would read as a
        /// missing earning channel on every sub-point milestone or contract reward.
        /// </summary>
        private static void AddEmittedRepLeg(
            ref EarningsWindowEmittedDeltas deltas,
            GameAction a,
            float repLeg,
            IReadOnlyList<GameStateEvent> events,
            string recordingId)
        {
            if (IsUnobservableWindowRepLeg(a, repLeg, events, recordingId))
            {
                deltas.UnobservableRepLegsSkipped++;
                deltas.UnobservableRepSkipped += repLeg;
                string causeKey = ConversionCause.KeyOf(a);
                if (!string.IsNullOrEmpty(causeKey))
                {
                    if (deltas.UnobservedRepCauses == null)
                        deltas.UnobservedRepCauses = new HashSet<string>(StringComparer.Ordinal);
                    deltas.UnobservedRepCauses.Add(a.Type.ToString() + "|" + causeKey);
                }
                return;
            }
            if (repLeg != 0.0 && IsConversionLegOfUnobservedCause(a, deltas.UnobservedRepCauses))
            {
                deltas.UnobservableRepLegsSkipped++;
                deltas.UnobservableRepSkipped += repLeg;
                deltas.UnobservedCauseConversionLegsSkipped++;
                return;
            }
            deltas.EmittedRepDelta += repLeg;
        }

        /// <summary>
        /// True when <paramref name="leg"/> is a strategy conversion leg
        /// (<see cref="ConversionLegBinding.IsCausedLeg"/>) whose cause, an award paid in
        /// reputation, is one of <paramref name="unobservedCauses"/>: an award whose reputation
        /// leg was left off the emitted side because <see cref="GameStateRecorder"/> captured
        /// no event for it. Stock's converter takes its share inside that same award, so the
        /// recorder saw only the net change, and missed it whole when the net fell under its
        /// threshold (a Fundraising Campaign taking a quarter of a 1.0 science milestone);
        /// the leg must go with its award, or the emitted side carries a debit the store side
        /// has no event for. Pure.
        /// </summary>
        internal static bool IsConversionLegOfUnobservedCause(
            GameAction leg,
            HashSet<string> unobservedCauses)
        {
            if (leg == null || unobservedCauses == null || unobservedCauses.Count == 0)
                return false;
            if (!ConversionLegBinding.IsCausedLeg(leg))
                return false;
            ConversionCause cause;
            if (!ConversionCause.TryParse(leg.ConversionCause, out cause))
                return false;
            if (cause.SourcePool != StockPool.Reputation)
                return false;
            return unobservedCauses.Contains(cause.Type.ToString() + "|" + cause.Key);
        }

        /// <summary>
        /// True when <paramref name="repLeg"/>, the reputation leg row
        /// <paramref name="a"/> adds to the emitted side of
        /// <see cref="ReconcileEarningsWindow"/>, is a change
        /// <see cref="GameStateRecorder"/> ignores (under its capture threshold, read
        /// reason-aware through <see cref="PostWalkActionReconciler.IsUnobservableReputationLeg"/>
        /// with the row's post-walk reason key) AND the store side holds no in-scope
        /// <c>ReputationChanged</c> event under that key within
        /// <see cref="PostWalkActionReconciler.PostWalkReconcileEpsilonSeconds"/> of the
        /// row. Such a leg can never have a store-side counterpart. A row whose type has
        /// no reason-keyed reputation event (strategy and synthetic sources), a zero leg,
        /// a leg at or above the threshold and a leg that met an event all return false
        /// and stay counted, so a real mismatch still WARNs. Pure.
        /// </summary>
        internal static bool IsUnobservableWindowRepLeg(
            GameAction a,
            double repLeg,
            IReadOnlyList<GameStateEvent> events,
            string recordingId)
        {
            if (a == null || repLeg == 0.0)
                return false;
            var expectation = PostWalkActionReconciler.ClassifyPostWalk(a);
            if (!expectation.Rep.Applies)
                return false;
            string reasonKey = expectation.Rep.ReasonKey ?? "";
            if (!PostWalkActionReconciler.IsUnobservableReputationLeg(
                    GameStateEventType.ReputationChanged, reasonKey, repLeg))
                return false;
            if (events == null)
                return true;
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e.eventType != GameStateEventType.ReputationChanged) continue;
                if (!string.Equals(e.key ?? "", reasonKey, StringComparison.Ordinal)) continue;
                if (!EventMatchesRecordingScope(e, recordingId)) continue;
                if (Math.Abs(e.ut - a.UT) > PostWalkActionReconciler.PostWalkReconcileEpsilonSeconds)
                    continue;
                return false;
            }
            return true;
        }

        private static void LogEarningsWindowUnobservableRepLegs(
            EarningsWindowEmittedDeltas emittedDeltas,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (emittedDeltas.UnobservableRepLegsSkipped == 0)
                return;

            ParsekLog.Verbose(Tag,
                $"ReconcileEarningsWindow: left {emittedDeltas.UnobservableRepLegsSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"reputation leg(s) totalling {PostWalkActionReconciler.FormatFixed1(emittedDeltas.UnobservableRepSkipped)} " +
                $"off the emitted side: below the ReputationChanged capture threshold with no store event " +
                $"(strategy conversion legs of such awards: {emittedDeltas.UnobservedCauseConversionLegsSkipped.ToString(CultureInfo.InvariantCulture)}) " +
                $"(scope='{recordingId ?? "(none)"}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}])");
        }

        /// <summary>
        /// The take-back legs of one row for the emitted side of
        /// <see cref="ReconcileEarningsWindow"/> (todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK):
        /// stock paid a repeat of a credited identity (a contract completed again in a flight
        /// after a rewind), the store side sums that captured payment, and the walk credits the
        /// row nothing (a duplicate) or only part of it. The take-back amounts are what stock
        /// paid on top of the walk's credit, so adding them makes the two sides compare like
        /// with like; the take-back itself is a pool patch after the commit, never an event in
        /// the window. Funds and science read the row's captured amounts; reputation reads the
        /// curved amount the reputation module took back for the row's id
        /// (<paramref name="repTakeBackDeltas"/>), else the row's nominal amount. Pure over its
        /// inputs.
        /// </summary>
        internal static void AddTakeBackLegs(
            ref EarningsWindowEmittedDeltas deltas,
            GameAction a,
            IReadOnlyDictionary<string, double> repTakeBackDeltas)
        {
            if (a == null || !a.HasTakeBack)
                return;
            double repLeg = a.TakeBackRep;
            double curvedRep;
            if (a.TakeBackRep != 0f && repTakeBackDeltas != null && !string.IsNullOrEmpty(a.ActionId)
                && repTakeBackDeltas.TryGetValue(a.ActionId, out curvedRep))
                repLeg = curvedRep;
            deltas.EmittedFundsDelta += a.TakeBackFunds;
            deltas.EmittedRepDelta += repLeg;
            deltas.EmittedSciDelta += a.TakeBackScience;
            deltas.TakeBackRowsFolded++;
        }

        /// <summary>
        /// Appends to <paramref name="walk"/> every strategy conversion row
        /// (<see cref="ConversionLegBinding.IsStrategyConversionRow"/>) in <paramref name="ledgerActions"/> that
        /// the store side of <see cref="ReconcileEarningsWindow"/> sees the event of, and
        /// that <paramref name="newActions"/> does not already carry. The conversion door
        /// (<see cref="OnStrategyCurrencyConversion"/>) writes these rows straight into the
        /// ledger, tagged like the award they divert from, so they are never in a commit's
        /// new rows, while the award's captured event is the NET pool move. The scope and
        /// window rule is the store side's own (<c>ComputeEarningsWindowStoreDeltas</c>):
        /// with a recording id, only rows carrying that tag, and a tagged row counts past
        /// <paramref name="endUT"/>; with none, every row in the window. A row is folded only
        /// while its award is on one side of the comparison (<see cref="IsConversionRowAwardSeen"/>):
        /// a re-commit of a recording whose award an earlier commit already converted and
        /// pruned holds neither the award's event nor its row, and folding the conversion
        /// legs alone read as a missing earning channel. Those rows are counted in
        /// <paramref name="unseenAwardRowsSkipped"/>. Returns how many rows it appended. Pure
        /// over its inputs.
        /// </summary>
        internal static int AppendInWindowStrategyConversionRows(
            List<GameAction> walk,
            IReadOnlyList<GameAction> newActions,
            IReadOnlyList<GameAction> ledgerActions,
            double startUT,
            double endUT,
            string recordingId,
            IReadOnlyList<GameStateEvent> events,
            out int unseenAwardRowsSkipped)
        {
            unseenAwardRowsSkipped = 0;
            if (walk == null || ledgerActions == null)
                return 0;

            int folded = 0;
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                var a = ledgerActions[i];
                if (a == null || !ConversionLegBinding.IsStrategyConversionRow(a)) continue;
                if (IsSameRowIn(newActions, a)) continue;

                bool scoped = string.IsNullOrEmpty(recordingId)
                    || string.Equals(a.RecordingId ?? "", recordingId, StringComparison.Ordinal);
                if (!scoped) continue;
                bool ownedByTag = !string.IsNullOrEmpty(recordingId);
                if (a.UT < startUT || (a.UT > endUT && !ownedByTag)) continue;
                if (!IsConversionRowAwardSeen(a, newActions, events, startUT, endUT, recordingId))
                {
                    unseenAwardRowsSkipped++;
                    continue;
                }

                walk.Add(a);
                folded++;
            }
            return folded;
        }

        /// <summary>
        /// True when the award strategy conversion row <paramref name="row"/> diverts from is on
        /// a side of <see cref="ReconcileEarningsWindow"/>: the store side holds an in-scope,
        /// in-window (the store side's own rule) funds, reputation or science change within
        /// <see cref="PostWalkActionReconciler.PostWalkReconcileEpsilonSeconds"/> of the row (stock
        /// pays the award and the converter's legs in one call, so its net move is captured at the
        /// row's moment), or <paramref name="newActions"/> carries the cause row the leg names
        /// (<see cref="ConversionCause"/>: its type and key, at the row's moment), whose gross the
        /// leg nets down whether or not the store saw it. Pure.
        /// </summary>
        internal static bool IsConversionRowAwardSeen(
            GameAction row,
            IReadOnlyList<GameAction> newActions,
            IReadOnlyList<GameStateEvent> events,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (row == null)
                return false;
            double eps = PostWalkActionReconciler.PostWalkReconcileEpsilonSeconds;
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    var e = events[i];
                    if (e.eventType != GameStateEventType.FundsChanged
                        && e.eventType != GameStateEventType.ReputationChanged
                        && e.eventType != GameStateEventType.ScienceChanged)
                        continue;
                    bool scoped = EventMatchesRecordingScope(e, recordingId);
                    if (!scoped) continue;
                    bool ownedByTag = !string.IsNullOrEmpty(recordingId);
                    if (e.ut < startUT || (e.ut > endUT && !ownedByTag)) continue;
                    if (Math.Abs(e.ut - row.UT) > eps) continue;
                    return true;
                }
            }
            ConversionCause cause;
            if (newActions != null && ConversionCause.TryParse(row.ConversionCause, out cause))
            {
                for (int i = 0; i < newActions.Count; i++)
                {
                    var a = newActions[i];
                    if (a == null || a.Type != cause.Type) continue;
                    if (Math.Abs(a.UT - row.UT) > eps) continue;
                    if (!string.Equals(ConversionCause.KeyOf(a), cause.Key, StringComparison.Ordinal))
                        continue;
                    return true;
                }
            }
            return false;
        }

        private static bool IsSameRowIn(IReadOnlyList<GameAction> actions, GameAction row)
        {
            if (actions == null) return false;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (ReferenceEquals(a, row)) return true;
                if (a != null && !string.IsNullOrEmpty(row.ActionId)
                    && string.Equals(a.ActionId, row.ActionId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The reputation amount a row inside the reputation seed moved stock's pool by,
        /// for the emitted side of <see cref="ReconcileEarningsWindow"/>. The walk zeroes
        /// such a row's <c>EffectiveRep</c> (the seed value already holds it) while the
        /// store side still sums the row's captured event, so reading <c>EffectiveRep</c>
        /// made every such row (a world-record bonus filed in the first commit of a save
        /// Parsek met mid-career) read 0. The row's nominal leg
        /// (<see cref="ResolveInsideSeedRepNominal"/>) is put through
        /// <see cref="ReputationModule.ApplyReputationCurve"/> at the store's own pool
        /// level at the row's UT (<see cref="ResolveStoreRepPoolAtUT"/>), which is how
        /// stock moved the pool. A pre-curved source is returned as is.
        /// </summary>
        internal static float EstimateInsideSeedRowRep(
            GameAction a,
            IReadOnlyList<GameStateEvent> events,
            double startUT,
            double endUT,
            string recordingId)
        {
            float nominal = ResolveInsideSeedRepNominal(a, out bool preCurved);
            if (nominal == 0f)
                return 0f;
            if (preCurved)
                return nominal;
            double pool = ResolveStoreRepPoolAtUT(events, a.UT, startUT, endUT, recordingId);
            return ReputationModule.ApplyReputationCurve(nominal, (float)pool).actualDelta;
        }

        /// <summary>
        /// The signed reputation leg <c>ReputationModule</c> would put through the curve
        /// for <paramref name="a"/> if it were outside the seed, mirroring each per-type
        /// arm there (including its <c>Effective</c> gates and the three pre-curved
        /// penalty sources, reported through <paramref name="preCurved"/>). Zero for a
        /// row type that moves no reputation. Pure.
        /// </summary>
        internal static float ResolveInsideSeedRepNominal(GameAction a, out bool preCurved)
        {
            preCurved = false;
            if (a == null)
                return 0f;
            switch (a.Type)
            {
                case GameActionType.ReputationEarning:
                    return a.NominalRep * a.ConversionShare;
                case GameActionType.ReputationPenalty:
                    if (a.RepPenaltySource == ReputationPenaltySource.Strategy
                        || a.RepPenaltySource == ReputationPenaltySource.KerbalDeath
                        || a.RepPenaltySource == ReputationPenaltySource.ContractDecline)
                    {
                        preCurved = true;
                        return -a.NominalPenalty;
                    }
                    return -a.NominalPenalty * a.ConversionShare;
                case GameActionType.MilestoneAchievement:
                    return a.Effective ? a.CreditedMilestoneRep : 0f;
                case GameActionType.ContractComplete:
                case GameActionType.ContractParameterComplete:
                    return a.Effective ? a.TransformedRepReward : 0f;
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    return a.Effective ? -a.RepPenalty : 0f;
                case GameActionType.StrategyActivate:
                    return -a.SetupReputationCost;
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// Stock's reputation pool just before a change at <paramref name="ut"/>, read off
        /// the store side's in-window, in-scope <c>ReputationChanged</c> events: the
        /// <c>valueBefore</c> of the earliest event at that UT, else the
        /// <c>valueAfter</c> of the latest event before it, else the <c>valueBefore</c> of
        /// the window's first event, else 0 (the curve's multiplier there is 1). Pure.
        /// </summary>
        internal static double ResolveStoreRepPoolAtUT(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            double startUT,
            double endUT,
            string recordingId)
        {
            const double sameUtEpsilon = 1e-6;
            bool haveAt = false, haveBefore = false, haveFirst = false;
            double atUt = double.MaxValue, atValue = 0.0;
            double beforeUt = double.MinValue, beforeValue = 0.0;
            double firstUt = double.MaxValue, firstValue = 0.0;
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    var e = events[i];
                    if (e.eventType != GameStateEventType.ReputationChanged) continue;
                    bool scoped = EventMatchesRecordingScope(e, recordingId);
                    if (!scoped) continue;
                    bool ownedByTag = !string.IsNullOrEmpty(recordingId);
                    if (e.ut < startUT || (e.ut > endUT && !ownedByTag)) continue;

                    if (e.ut < firstUt)
                    {
                        firstUt = e.ut;
                        firstValue = e.valueBefore;
                        haveFirst = true;
                    }
                    if (Math.Abs(e.ut - ut) <= sameUtEpsilon)
                    {
                        if (!haveAt || e.ut < atUt)
                        {
                            atUt = e.ut;
                            atValue = e.valueBefore;
                            haveAt = true;
                        }
                    }
                    else if (e.ut < ut && e.ut >= beforeUt)
                    {
                        beforeUt = e.ut;
                        beforeValue = e.valueAfter;
                        haveBefore = true;
                    }
                }
            }
            if (haveAt) return atValue;
            if (haveBefore) return beforeValue;
            if (haveFirst) return firstValue;
            return 0.0;
        }

        private static void LogEarningsWindowBlindSpotFolds(
            EarningsWindowEmittedDeltas emittedDeltas,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (emittedDeltas.InsideSeedRepRowsCounted == 0
                && emittedDeltas.StrategyConversionRowsFolded == 0
                && emittedDeltas.TakeBackRowsFolded == 0)
            {
                return;
            }

            ParsekLog.Verbose(Tag,
                $"ReconcileEarningsWindow: counted {emittedDeltas.InsideSeedRepRowsCounted.ToString(CultureInfo.InvariantCulture)} " +
                $"inside-seed reputation row(s) at stock's curve and folded " +
                $"{emittedDeltas.StrategyConversionRowsFolded.ToString(CultureInfo.InvariantCulture)} " +
                $"ledger strategy conversion row(s) and the take-back of " +
                $"{emittedDeltas.TakeBackRowsFolded.ToString(CultureInfo.InvariantCulture)} row(s) stock paid again " +
                $"into the emitted side " +
                $"(scope='{recordingId ?? "(none)"}', window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}])");
        }

        private static void LogEarningsWindowActionSummary(
            EarningsWindowEmittedDeltas emittedDeltas,
            double startUT,
            double endUT)
        {
            // #438: single Verbose summary covering the three newly-handled action
            // types so their contribution to emittedFundsDelta is visible in KSP.log
            // without emitting one log line per loop iteration.
            if (emittedDeltas.ContractAcceptCount > 0
                || emittedDeltas.FacilityUpgradeCount > 0
                || emittedDeltas.FacilityRepairCount > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ReconcileEarningsWindow: summed {emittedDeltas.ContractAcceptCount} ContractAccept, " +
                    $"{emittedDeltas.FacilityUpgradeCount} FacilityUpgrade, {emittedDeltas.FacilityRepairCount} FacilityRepair " +
                    $"into emittedFundsDelta window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}]");
            }
        }

        private static void WarnOnEarningsWindowMismatches(EarningsWindowCheck check)
        {
            if (check == null)
                return;
            EarningsWindowStoreDeltas storeDeltas = check.Store;
            EarningsWindowEmittedDeltas emittedDeltas = check.Emitted;
            IReadOnlyList<GameStateEvent> events = check.Events;
            double startUT = check.StartUT, endUT = check.EndUT;
            string recordingId = check.RecordingId;

            if (check.FundsOff != 0.0)
            {
                ParsekLog.Warn(Tag,
                    $"Earnings reconciliation (funds): store delta={PostWalkActionReconciler.FormatFixed1(storeDeltas.DroppedFundsDelta)} vs " +
                    $"ledger emitted delta={PostWalkActionReconciler.FormatFixed1(emittedDeltas.EmittedFundsDelta)} — missing earning channel? " +
                    $"window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}]");
            }
            if (check.RepOff != 0.0)
            {
                ParsekLog.Warn(Tag,
                    $"Earnings reconciliation (rep): store delta={PostWalkActionReconciler.FormatFixed1(storeDeltas.DroppedRepDelta)} vs " +
                    $"ledger emitted delta={PostWalkActionReconciler.FormatFixed1(emittedDeltas.EmittedRepDelta)} — missing earning channel? " +
                    $"window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}]");
            }
            if (check.SciOff != 0.0)
            {
                string message =
                    $"Earnings reconciliation (sci): store delta={PostWalkActionReconciler.FormatFixed1(storeDeltas.DroppedSciDelta)} vs " +
                    $"ledger emitted delta={PostWalkActionReconciler.FormatFixed1(emittedDeltas.EmittedSciDelta)} — missing earning channel? " +
                    $"window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}]";
                string warnKey = string.Format(
                    CultureInfo.InvariantCulture,
                    "commit:sci:{0}:{1:F3}:{2:F3}:{3:F3}:{4:F3}",
                    recordingId ?? "",
                    startUT,
                    endUT,
                    storeDeltas.DroppedSciDelta,
                    emittedDeltas.EmittedSciDelta);
                if (PostWalkActionReconciler.LogReconcileWarnOnce(warnKey, message))
                {
                    LogScienceCommitReconcileDumpOnce(
                        warnKey,
                        events,
                        emittedDeltas.EffectiveScienceActions,
                        startUT,
                        endUT,
                        recordingId);
                }
            }
        }

        private static double SumCommitWindowScienceDelta(
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> effectiveScienceActions,
            double startUT,
            double endUT,
            string recordingId,
            double windowScopedSciDelta)
        {
            if (events == null || events.Count == 0)
                return 0.0;
            if (effectiveScienceActions == null || effectiveScienceActions.Count == 0)
                return windowScopedSciDelta;

            double matchedSciDelta = windowScopedSciDelta;
            int extendedCount = 0;
            int widenedUntaggedCount = 0;

            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];
                if (evt.eventType != GameStateEventType.ScienceChanged)
                    continue;
                if (evt.ut >= startUT)
                    continue;
                if (evt.ut > endUT)
                    continue;
                if (!string.IsNullOrEmpty(evt.recordingId ?? ""))
                    continue;
                if (!DoesScienceEventMatchAnyCommitAction(
                        evt,
                        effectiveScienceActions,
                        startUT,
                        endUT,
                        recordingId,
                        out bool matchedViaUntaggedWindow))
                {
                    continue;
                }

                matchedSciDelta += (evt.valueAfter - evt.valueBefore);
                extendedCount++;
                if (matchedViaUntaggedWindow)
                    widenedUntaggedCount++;
            }

            if (extendedCount > 0 && widenedUntaggedCount > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ReconcileEarningsWindow: extended science delta with {extendedCount} " +
                    $"including {widenedUntaggedCount} untagged pre-recording event(s) " +
                    $"window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}] scope='{recordingId ?? "(none)"}'");
            }

            return matchedSciDelta;
        }

        private static bool DoesScienceEventMatchAnyCommitAction(
            GameStateEvent evt,
            IReadOnlyList<GameAction> effectiveScienceActions,
            double startUT,
            double endUT,
            string recordingId,
            out bool matchedViaUntaggedWindow)
        {
            matchedViaUntaggedWindow = false;

            if (effectiveScienceActions == null || effectiveScienceActions.Count == 0)
                return evt.ut >= startUT && evt.ut <= endUT && EventMatchesRecordingScope(evt, recordingId);

            for (int i = 0; i < effectiveScienceActions.Count; i++)
            {
                var action = effectiveScienceActions[i];
                if (action == null)
                    continue;
                if (!PostWalkActionReconciler.TryGetPersistedScienceActionWindow(
                        action,
                        out double actionStartUt,
                        out double actionEndUt,
                        out bool ignoredCollapsedPersistedSpan))
                {
                    actionStartUt = action.StartUT;
                    actionEndUt = action.EndUT;
                }
                if (evt.ut < actionStartUt || evt.ut > actionEndUt)
                    continue;
                if (!string.Equals(
                        evt.key ?? "",
                        PostWalkActionReconciler.GetScienceChangedReasonKey(action),
                        StringComparison.Ordinal))
                {
                    continue;
                }
                if (!PostWalkActionReconciler.DoesScienceEventMatchActionScope(
                        evt,
                        action,
                        actionStartUt,
                        actionEndUt,
                        out bool viaUntaggedWindow))
                    continue;

                matchedViaUntaggedWindow = viaUntaggedWindow;
                return true;
            }

            return false;
        }

        private static void LogScienceCommitReconcileDumpOnce(
            string dumpKey,
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> effectiveScienceActions,
            double startUT,
            double endUT,
            string recordingId)
        {
            if (events == null || events.Count == 0)
                return;
            if (!PostWalkActionReconciler.TryRegisterCommitDumpKey(dumpKey))
                return;

            double dumpStartUt = startUT - 5.0;
            double dumpEndUt = endUT + 5.0;
            var lines = new List<string>();
            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];
                if (evt.eventType != GameStateEventType.ScienceChanged)
                    continue;
                if (evt.ut < dumpStartUt || evt.ut > dumpEndUt)
                    continue;

                bool matched = DoesScienceEventMatchAnyCommitAction(
                    evt,
                    effectiveScienceActions,
                    startUT,
                    endUT,
                    recordingId,
                    out bool viaUntaggedWindow);

                lines.Add(PostWalkActionReconciler.FormatScienceEventForReconcileDump(evt, matched, viaUntaggedWindow));
            }

            string detail = lines.Count == 0
                ? "(no ScienceChanged events in dump window)"
                : string.Join(" | ", lines.ToArray());
            ParsekLog.Error(Tag,
                $"Science reconcile dump (commit): window=[{PostWalkActionReconciler.FormatFixed1(startUT)},{PostWalkActionReconciler.FormatFixed1(endUT)}] " +
                $"scope='{recordingId ?? "(none)"}' events={detail}");
        }

        /// <summary>
        /// Pure classifier: maps a KSC-path <see cref="GameAction"/> to its reconciliation
        /// class + expected paired resource event. Used by <see cref="ReconcileKscAction"/>.
        /// <para>
        /// Event keys are <c>TransactionReasons.ToString()</c> as written by
        /// <see cref="GameStateRecorder"/>'s <c>OnFundsChanged</c> / <c>OnScienceChanged</c> /
        /// <c>OnReputationChanged</c> handlers (see their <c>key = reason.ToString()</c>
        /// lines).
        /// </para>
        /// </summary>
        internal static KscActionExpectation ClassifyAction(GameAction action)
        {
            return KscActionExpectationClassifier.ClassifyAction(action);
        }

        /// <summary>Compatibility facade for <see cref="KscActionReconciler.ReconcileKscAction"/>.</summary>
        internal static void ReconcileKscAction(
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> ledgerActions,
            GameAction action,
            double ut)
        {
            KscActionReconciler.ReconcileKscAction(events, ledgerActions, action, ut);
        }

        internal static void ReconcilePostWalk(
            IReadOnlyList<GameStateEvent> events,
            IReadOnlyList<GameAction> actions,
            double? utCutoff,
            Func<PostWalkActionReconciler.PendingScienceCredit> pendingScienceCredit = null)
        {
            PostWalkActionReconciler.ReconcilePostWalk(events, actions, utCutoff, pendingScienceCredit);
        }

        /// <summary>
        /// The pending stock science credit <c>KspStatePatcher.PatchScience</c> holds forward
        /// (<see cref="GetPendingRecentKscScienceCredit"/>) and the clock it is read at, for
        /// the post-walk reconcile, which reads it only when a science comparison observed
        /// more than the ledger holds.
        /// </summary>
        internal static PostWalkActionReconciler.PendingScienceCredit ReadPendingScienceCreditForPostWalk()
        {
            return new PostWalkActionReconciler.PendingScienceCredit(
                GetPendingRecentKscScienceCredit(), GetRawClockUT());
        }

        // Mirrored in GameStateEventConverter.EventMatchesRecordingScope; keep the two in sync.
        private static bool EventMatchesRecordingScope(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return true;

            string eventRecordingId = evt.recordingId ?? "";
            return string.Equals(eventRecordingId, recordingId, StringComparison.Ordinal);
        }
    }
}
