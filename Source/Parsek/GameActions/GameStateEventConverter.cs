using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Converts recorded <see cref="GameStateEvent"/> data into <see cref="GameAction"/> entries
    /// for the ledger timeline. Each convertible event type maps to a specific GameActionType;
    /// events that are purely informational (resource deltas, status changes) are skipped.
    ///
    /// Also converts <see cref="PendingScienceSubject"/> entries into ScienceEarning actions.
    /// ContractAccepted backfill may consult the stored contract snapshot when older event
    /// detail rows predate newer fields.
    /// </summary>
    internal static class GameStateEventConverter
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Tag = "GameStateEventConverter";

        // Stock CurrencyExchanger reason keys (TransactionReasons.ToString()). The
        // recorder stores ReputationChanged / FundsChanged events keyed by reason; these
        // two plus ContractDecline below are the only resource-change reasons converted
        // into ledger actions. See fix-bailout-grant-currency-exchange-capture.md.
        internal const string StrategyInputReasonKey = "StrategyInput";
        internal const string StrategyOutputReasonKey = "StrategyOutput";

        // Stock Contract.Decline subtracts Career.RepLossDeclined under this reason and no
        // other channel carries it (the ContractDeclined event fires BEFORE the
        // subtraction, from SetState, and carries no amount).
        internal const string ContractDeclineReasonKey = "ContractDecline";

        /// <summary>
        /// Converts a list of GameStateEvents into GameActions, filtering to the given UT range
        /// and skipping non-convertible event types. When <paramref name="recordingId"/> is
        /// supplied, only events tagged to that recording are converted. Returns only non-null
        /// conversions.
        /// </summary>
        /// <param name="events">Source events (may contain non-convertible types).</param>
        /// <param name="recordingId">Recording that produced these events.</param>
        /// <param name="startUT">Inclusive lower bound on event UT.</param>
        /// <param name="endUT">Inclusive upper bound on event UT.</param>
        internal static List<GameAction> ConvertEvents(
            IReadOnlyList<GameStateEvent> events, string recordingId, double startUT, double endUT)
        {
            var result = new List<GameAction>();

            if (events == null || events.Count == 0)
            {
                ParsekLog.Verbose(Tag, "ConvertEvents: empty or null events list, returning 0 actions");
                return result;
            }

            int skipped = 0;
            int outOfRange = 0;
            int converted = 0;
            int sequence = 1;
            int contractDuplicatesSkipped = 0;
            var skippedByType = new Dictionary<GameStateEventType, int>();

            // Bug 1 belt-and-suspenders (fix-funds-economy-divergence §3.2a): even if a
            // pre-existing duplicate-completion burst is already in the store (recorded
            // before the recorder debounce shipped, or via a path that bypassed it), this
            // commit-time chokepoint must not double-bake a contract-lifecycle reward. Track
            // converted contract-lifecycle actions by (Type, ContractId, UT-bucket) within
            // THIS batch and skip a duplicate. The UT bucket reuses the resource-coalesce
            // window so re-fires within the same instant collapse the same way the carried
            // resource events already did.
            var seenContractActionKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];

                bool scoped = EventMatchesRecordingScope(evt, recordingId);

                // BUG-A: an event explicitly tagged to the recording being committed is
                // owned by it regardless of how far past the recording's trajectory
                // window its UT falls. On-rails time-warp phases emit no per-frame
                // trajectory, so the window can end long before the last live tagged
                // capture (e.g. Mun milestone / progression rewards earned after a warp).
                // The capture tag is authoritative ownership, so the upper bound is
                // bypassed for owned events. The lower bound still applies (pre-start
                // captures whose tag drifted onto a later recording are not this
                // recording's, mirroring the #528 pre-start science rule), and untagged /
                // cross-recording events keep both bounds.
                bool ownedByTag = !string.IsNullOrEmpty(recordingId) && scoped;
                bool beforeStart = evt.ut < startUT;
                bool afterEnd = evt.ut > endUT;
                if (beforeStart || (afterEnd && !ownedByTag))
                {
                    outOfRange++;
                    continue;
                }

                if (!scoped)
                {
                    skipped++;
                    IncrementEventTypeCount(skippedByType, evt.eventType);
                    continue;
                }

                var action = ConvertEvent(evt, recordingId);
                if (action != null)
                {
                    if (IsContractLifecycleAction(action.Type)
                        && !seenContractActionKeys.Add(BuildContractDedupKey(action)))
                    {
                        // A duplicate contract-lifecycle action for the same (Type,
                        // ContractId, UT-bucket) already converted in this batch — drop it.
                        contractDuplicatesSkipped++;
                        skipped++;
                        IncrementEventTypeCount(skippedByType, evt.eventType);
                        continue;
                    }

                    action.Sequence = sequence++;
                    result.Add(action);
                    converted++;
                }
                else
                {
                    skipped++;
                    IncrementEventTypeCount(skippedByType, evt.eventType);
                }
            }

            if (contractDuplicatesSkipped > 0)
                ParsekLog.Info(Tag,
                    string.Format(IC,
                        "ConvertEvents: dropped {0} duplicate contract-lifecycle action(s) within the batch (stock re-fire dedup), recordingId={1}",
                        contractDuplicatesSkipped,
                        recordingId ?? "(none)"));

            ParsekLog.Info(Tag,
                FormatConvertEventsSummary(
                    converted,
                    skipped,
                    outOfRange,
                    events.Count,
                    recordingId,
                    skippedByType));

            return result;
        }

        /// <summary>True for the contract-lifecycle <see cref="GameActionType"/>s
        /// (Accept/Complete/ParameterComplete/Fail/Cancel) that the §3.2a intra-batch dedup
        /// guards.</summary>
        private static bool IsContractLifecycleAction(GameActionType type)
        {
            return type == GameActionType.ContractAccept
                || type == GameActionType.ContractComplete
                || type == GameActionType.ContractParameterComplete
                || type == GameActionType.ContractFail
                || type == GameActionType.ContractCancel;
        }

        /// <summary>
        /// Intra-batch dedup key for a contract-lifecycle action: (Type, ContractId,
        /// UT-bucket). The UT bucket quantizes by <see cref="GameStateStore.ResourceCoalesceEpsilon"/>
        /// so re-fires within the same coalesce window land in the same bucket and collapse
        /// (matching how the carried resource events already coalesce in the store).
        ///
        /// NOTE: this is UT BUCKETING, not a true |dt| &lt;= window compare, so two re-fires
        /// that straddle a bucket boundary (e.g. 0.099s and 0.101s) would fall in adjacent
        /// buckets and NOT collapse here. That is acceptable because this is only the
        /// belt-and-suspenders commit-time path; the PRIMARY defense is the recorder debounce
        /// (GameStateRecorder.IsDuplicateContractCompletion), which uses a true |dt| &lt;= window
        /// compare against the last-seen UT and runs before the event ever reaches the store.
        /// The observed stock re-fire burst sits at a single stable UT, so every copy floors
        /// to one bucket and collapses.
        /// </summary>
        /// A parameter row's key also carries its parameter id, so two parameters of one
        /// contract completing in the same instant stay two rows.
        private static string BuildContractDedupKey(GameAction action)
        {
            long bucket = (long)Math.Floor(action.UT / GameStateStore.ResourceCoalesceEpsilon);
            string key = ((int)action.Type).ToString(IC) + "|"
                + (action.ContractId ?? "") + "|"
                + bucket.ToString(IC);
            if (action.Type == GameActionType.ContractParameterComplete)
                key += "|" + (action.ContractParameterId ?? "");
            return key;
        }

        internal static string FormatConvertEventsSummary(
            int converted,
            int skipped,
            int outOfRange,
            int total,
            string recordingId,
            IDictionary<GameStateEventType, int> skippedByType)
        {
            return string.Format(IC,
                "ConvertEvents: converted={0}, skipped={1}, outOfRange={2}, total={3}, recordingId={4}, skippedByType={5}",
                converted,
                skipped,
                outOfRange,
                total,
                recordingId ?? "(none)",
                FormatEventTypeCounts(skippedByType));
        }

        internal static string FormatEventTypeCounts(IDictionary<GameStateEventType, int> counts)
        {
            if (counts == null || counts.Count == 0)
                return "(none)";

            var keys = new List<GameStateEventType>(counts.Keys);
            keys.Sort((left, right) => string.CompareOrdinal(left.ToString(), right.ToString()));
            var parts = new List<string>(keys.Count);
            foreach (var key in keys)
            {
                int count = counts[key];
                if (count <= 0)
                    continue;
                parts.Add(key + ":" + count.ToString(IC));
            }

            return parts.Count == 0 ? "(none)" : string.Join(",", parts);
        }

        private static void IncrementEventTypeCount(
            IDictionary<GameStateEventType, int> counts,
            GameStateEventType eventType)
        {
            int current;
            counts.TryGetValue(eventType, out current);
            counts[eventType] = current + 1;
        }

        // Mirrored in LedgerOrchestrator.EventMatchesRecordingScope; keep the two in sync.
        private static bool EventMatchesRecordingScope(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return true;

            string eventRecordingId = evt.recordingId ?? "";
            return string.Equals(eventRecordingId, recordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Converts a single GameStateEvent to a GameAction.
        /// Returns null for event types that have no GameAction equivalent
        /// (CrewStatusChanged, CrewRemoved, ContractOffered, ContractDeclined; a dismissal is
        /// CrewDismissed, not CrewRemoved), and for a
        /// FacilityDowngraded event no stock DowngradeFacility call produced (one with no
        /// <c>cost=</c> detail). FundsChanged / ReputationChanged / ScienceChanged
        /// return null for every reason EXCEPT their one strategy currency-exchange
        /// carve-out each, plus the ReputationChanged(ContractDecline) penalty - see the
        /// comment block on those three cases below.
        /// </summary>
        internal static GameAction ConvertEvent(GameStateEvent evt, string recordingId)
        {
            GameAction action = ConvertEventCore(evt, recordingId);
            // The row was captured when its event was (committed-value rule plan 2.3).
            if (action != null && action.CaptureSequence == 0)
                action.CaptureSequence = CaptureSequence.FromEvent(evt.captureSequence);
            // The row names its capture (design 3.15 step 3): the ledger dedup collapses it
            // only onto a row of the same capture number.
            if (action != null && evt.captureSequence > 0
                && action.CaptureSequence == evt.captureSequence)
                action.HasEventCaptureIdentity = true;
            return action;
        }

        private static GameAction ConvertEventCore(GameStateEvent evt, string recordingId)
        {
            switch (evt.eventType)
            {
                case GameStateEventType.TechResearched:
                    return ConvertTechResearched(evt, recordingId);

                case GameStateEventType.PartPurchased:
                    return ConvertPartPurchased(evt, recordingId);

                case GameStateEventType.PartUpgradePurchased:
                    return ConvertPartUpgradePurchased(evt, recordingId);

                case GameStateEventType.FacilityUpgraded:
                    return ConvertFacilityUpgraded(evt, recordingId);

                case GameStateEventType.FacilityDowngraded:
                    return ConvertFacilityDowngraded(evt, recordingId);

                case GameStateEventType.BuildingDestroyed:
                    return ConvertBuildingDestroyed(evt, recordingId);

                case GameStateEventType.BuildingRepaired:
                    return ConvertBuildingRepaired(evt, recordingId);

                case GameStateEventType.CrewHired:
                    return ConvertCrewHired(evt, recordingId);

                case GameStateEventType.CrewDismissed:
                    return ConvertCrewDismissed(evt, recordingId);

                case GameStateEventType.ContractAccepted:
                    return ConvertContractAccepted(evt, recordingId);

                case GameStateEventType.ContractCompleted:
                    return ConvertContractCompleted(evt, recordingId);

                case GameStateEventType.ContractParameterCompleted:
                    return ConvertContractParameterCompleted(evt, recordingId);

                case GameStateEventType.ContractFailed:
                    return ConvertContractFailed(evt, recordingId);

                case GameStateEventType.ContractCancelled:
                    return ConvertContractCancelled(evt, recordingId);

                case GameStateEventType.MilestoneAchieved:
                    return ConvertMilestoneAchieved(evt, recordingId);

                case GameStateEventType.KerbalRescued:
                    return ConvertKerbalRescued(evt, recordingId);

                case GameStateEventType.ExperienceGained:
                    return ConvertExperienceGained(evt, recordingId);

                case GameStateEventType.ResourceScanCompleted:
                    return ConvertResourceScanCompleted(evt, recordingId);

                case GameStateEventType.MilestoneKindAdded:
                    return ConvertMilestoneKindAdded(evt, recordingId);

                case GameStateEventType.MilestoneRecordReached:
                    return ConvertMilestoneRecordReached(evt, recordingId);

                case GameStateEventType.ModProgressMade:
                    return ConvertModProgressMade(evt, recordingId);

                case GameStateEventType.VesselDestroyed:
                    return ConvertVesselDestroyed(evt, recordingId);

                case GameStateEventType.VesselDamaged:
                    return ConvertVesselDamaged(evt, recordingId);

                case GameStateEventType.ScienceLabCredited:
                    return ConvertScienceLabCredited(evt, recordingId);

                case GameStateEventType.StrategyActivated:
                    return ConvertStrategyActivated(evt, recordingId);

                case GameStateEventType.StrategyDeactivated:
                    return ConvertStrategyDeactivated(evt, recordingId);

                // FundsChanged / ReputationChanged / ScienceChanged are normally dropped
                // (see the comment below), with ONE carve-out EACH: stock
                // CurrencyExchanger / CurrencyConverter strategies move currency via
                // direct AddFunds/AddReputation/AddScience under the dedicated reasons
                // StrategyOutput / StrategyInput, which no other channel captures. The
                // carve-out is ONE DIRECTION PER CURRENCY, keyed on the exact reason
                // observed for that currency:
                //   - FundsChanged      StrategyOutput only (Bail-Out Grant's funds OUT)
                //   - ReputationChanged StrategyInput  only (Bail-Out Grant's rep IN)
                //   - ScienceChanged    StrategyInput  only (Patents Licensing's sci IN)
                // Every other reason on all three still returns null. See
                // docs/dev/plans/fix-bailout-grant-currency-exchange-capture.md and the
                // STRATEGY-SCIENCE-CONVERSION-LEAK entry in docs/dev/todo-and-known-bugs.md.
                //
                // ReputationChanged has ONE more carve-out that is not a strategy leg:
                // ContractDecline (stock Contract.Decline's Career.RepLossDeclined), which
                // no other channel carries - see ConvertContractDeclineReputation.
                case GameStateEventType.FundsChanged:
                    return ConvertStrategyExchangeFunds(evt, recordingId);

                case GameStateEventType.ReputationChanged:
                    if (string.Equals(evt.key, ContractDeclineReasonKey, StringComparison.Ordinal))
                        return ConvertContractDeclineReputation(evt, recordingId);
                    return ConvertStrategyExchangeReputation(evt, recordingId);

                case GameStateEventType.ScienceChanged:
                    return ConvertStrategyExchangeScience(evt, recordingId);

                // Skipped event types - no GameAction equivalent.
                //
                // DO NOT try to "fix" this by re-emitting ScienceChanged (or non-strategy
                // FundsChanged/ReputationChanged) as ScienceEarning/FundsEarning/
                // ReputationEarning. The earning values already flow through dedicated
                // channels:
                //   - Recovery        via LedgerOrchestrator.CreateVesselCostActions
                //   - ContractReward  via ConvertContractCompleted (the contract's own reward)
                //                     and ConvertContractParameterCompleted (each parameter's
                //                     reward), both reading detail
                //   - Milestone       via ConvertMilestoneAchieved (reads detail)
                //   - ScienceEarning  via ConvertScienceSubjects (PendingScienceSubjects)
                // Re-emitting from the Changed events would double-count against every
                // one of those channels at the same UT, and GetActionKey for FundsEarning
                // keys off RecordingId alone so dedup would NOT save us.
                //
                // #394 reconciliation: LedgerOrchestrator.ReconcileEarningsWindow runs at
                // commit time and WARNs if these dropped deltas disagree with the effective
                // emitted actions — so regressions in any channel surface loudly without
                // needing to re-emit here.
                //
                // CrewRemoved is stock's KerbalRoster.Remove (applicant expiry, the Lost
                // list's dead removal), NOT a dismissal: a dismissal is CrewDismissed
                // (OnCrewmemberSacked), converted above.
                case GameStateEventType.CrewStatusChanged:
                case GameStateEventType.CrewRemoved:
                case GameStateEventType.ContractOffered:
                case GameStateEventType.ContractDeclined:
                    return null;

                default:
                    ParsekLog.Warn(Tag,
                        $"Unknown event type {evt.eventType} — skipping");
                    return null;
            }
        }

        /// <summary>
        /// Converts a list of PendingScienceSubjects into ScienceEarning GameActions.
        /// Each row is dated at its capture UT (design 3.15 step 2), so the walk orders a
        /// transmission against every other row by when stock paid it, not by when its
        /// recording ended. <c>StartUT</c> keeps the capture moment and <c>EndUT</c> the
        /// recording end: the observed science window the reconcilers read. A subject with
        /// no known capture UT (0) stays dated at the recording end. A tagged subject captured
        /// after the recording's window (BUG-A below: on-rails warp, or a tail trim that moved
        /// the end earlier than an idle transmission) is dated at its capture UT too, with
        /// <c>StartUT</c> and <c>EndUT</c> collapsed onto the capture: dated at the end it
        /// would sort before captures that really came first and could take the earliest-first
        /// subject cap from them after a rewind. Its owner is its tag, not its date.
        /// </summary>
        /// <param name="subjects">Science subjects to convert.</param>
        /// <param name="recordingId">Recording that produced these subjects.</param>
        /// <param name="startUT">Owning recording start UT.</param>
        /// <param name="endUT">Owning recording end/commit UT.</param>
        internal static List<GameAction> ConvertScienceSubjects(
            IReadOnlyList<PendingScienceSubject> subjects,
            string recordingId,
            double startUT,
            double endUT)
        {
            var result = new List<GameAction>();

            if (subjects == null || subjects.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    "ConvertScienceSubjects: empty or null subjects list, returning 0 actions");
                return result;
            }

            int sequence = 1;
            int taggedMatches = 0;
            int untaggedInWindow = 0;
            int skippedCrossRecording = 0;
            int skippedOutsideWindow = 0;
            int captureIdentified = 0;
            int captureDated = 0;
            int endAnchored = 0;
            int afterWindowDated = 0;

            for (int i = 0; i < subjects.Count; i++)
            {
                var subj = subjects[i];

                if (string.IsNullOrEmpty(subj.subjectId))
                {
                    ParsekLog.Warn(Tag,
                        $"ConvertScienceSubjects: skipping subject at index {i} — empty subjectId");
                    continue;
                }

                if (subj.science <= 0f)
                {
                    ParsekLog.Verbose(Tag,
                        $"ConvertScienceSubjects: skipping subject '{subj.subjectId}' — " +
                        $"non-positive science ({subj.science.ToString("R", IC)})");
                    continue;
                }

                if (!TryResolveScienceSubjectStartUt(
                        subj,
                        recordingId,
                        startUT,
                        endUT,
                        out double resolvedStartUt,
                        out bool matchedViaUntaggedWindow,
                        out bool skippedDueToCrossRecording))
                {
                    if (skippedDueToCrossRecording)
                        skippedCrossRecording++;
                    else
                        skippedOutsideWindow++;
                    continue;
                }

                if (matchedViaUntaggedWindow)
                    untaggedInWindow++;
                else
                    taggedMatches++;

                double rowUt = ResolveScienceRowUt(subj.captureUT, endUT);
                bool afterWindow = IsScienceCaptureAfterWindow(subj.captureUT, endUT);
                double windowStartUt = afterWindow ? subj.captureUT : resolvedStartUt;
                double windowEndUt = afterWindow ? subj.captureUT : endUT;
                if (!(subj.captureUT > 0.0))
                    endAnchored++;
                else
                    captureDated++;
                if (afterWindow)
                {
                    afterWindowDated++;
                    ParsekLog.Verbose(Tag,
                        $"ConvertScienceSubjects: subject '{subj.subjectId}' captured after the " +
                        $"recording window (captureUT={subj.captureUT.ToString("R", IC)} > " +
                        $"endUT={endUT.ToString("R", IC)}) - dated at its capture UT, " +
                        $"owner by tag recordingId={recordingId ?? "(none)"}");
                }

                var action = new GameAction
                {
                    UT = rowUt,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = recordingId,
                    SubjectId = subj.subjectId,
                    ScienceAwarded = subj.science,
                    Method = ResolveScienceMethod(subj.reasonKey),
                    SubjectMaxValue = subj.subjectMaxValue,
                    ScienceGainMultiplier =
                        GameAction.NormalizeScienceGainMultiplier(subj.scienceGainMultiplier),
                    StartUT = (float)windowStartUt,
                    EndUT = (float)windowEndUt,
                    ScienceCaptureDated = IsScienceCaptureDated(subj.captureUT),
                    Sequence = sequence++
                };
                // The row IS the capture: every conversion of one capture yields the same
                // ActionId, so LedgerOrchestrator.DeduplicateAgainstLedger can tell a
                // re-file (same id) from a second same-instant award (fresh id).
                if (!string.IsNullOrEmpty(subj.captureActionId))
                {
                    action.ActionId = subj.captureActionId;
                    action.HasScienceCaptureIdentity = true;
                    captureIdentified++;
                }
                result.Add(action);
            }

            ParsekLog.Info(Tag,
                $"ConvertScienceSubjects: converted={result.Count} from {subjects.Count} subjects, " +
                $"recordingId={recordingId ?? "(none)"}, tagged={taggedMatches}, " +
                $"untaggedInWindow={untaggedInWindow}, skippedCrossRecording={skippedCrossRecording}, " +
                $"skippedOutsideWindow={skippedOutsideWindow}, captureIdentified={captureIdentified}, " +
                $"captureDated={captureDated}, endAnchored={endAnchored}, " +
                $"afterWindowDated={afterWindowDated}");

            return result;
        }

        /// <summary>
        /// Pure: the UT a converted science row is dated at. Its capture UT when the subject
        /// carries one (positive, finite), inside the recording window or after it; the
        /// recording end when it does not, since a subject with no capture UT gives no basis
        /// to date it earlier than the end of the flight that holds it. A capture before the
        /// recording start never reaches here (#528 rejects it).
        /// </summary>
        internal static double ResolveScienceRowUt(double captureUt, double endUT)
        {
            if (!IsScienceCaptureDated(captureUt))
                return endUT;
            return captureUt;
        }

        /// <summary>
        /// Pure: true when a subject's capture UT is usable, so its row is dated at the
        /// capture (<see cref="ResolveScienceRowUt"/>) and stamped
        /// <see cref="GameAction.ScienceCaptureDated"/>.
        /// </summary>
        internal static bool IsScienceCaptureDated(double captureUt)
        {
            return captureUt > 0.0 && !double.IsInfinity(captureUt);
        }

        /// <summary>
        /// Pure: true when a usable capture UT lies after the recording's end bound (only a
        /// tagged subject converts in that case, BUG-A).
        /// </summary>
        internal static bool IsScienceCaptureAfterWindow(double captureUt, double endUT)
        {
            return captureUt > 0.0 && !double.IsInfinity(captureUt) && captureUt > endUT;
        }

        private static bool TryResolveScienceSubjectStartUt(
            PendingScienceSubject subject,
            string recordingId,
            double defaultStartUT,
            double endUT,
            out double resolvedStartUt,
            out bool matchedViaUntaggedWindow,
            out bool skippedDueToCrossRecording)
        {
            resolvedStartUt = defaultStartUT;
            matchedViaUntaggedWindow = false;
            skippedDueToCrossRecording = false;

            string subjectRecordingId = subject.recordingId ?? "";
            string ownerRecordingId = recordingId ?? "";
            if (!string.IsNullOrEmpty(subjectRecordingId))
            {
                if (!string.Equals(subjectRecordingId, ownerRecordingId, StringComparison.Ordinal))
                {
                    skippedDueToCrossRecording = true;
                    return false;
                }

                if (!TryResolveTaggedScienceWindowStart(subject, defaultStartUT, endUT, out resolvedStartUt))
                    return false;

                return true;
            }

            double captureUt = subject.captureUT;
            if (!IsScienceCaptureWithinRecordingWindow(captureUt, defaultStartUT, endUT))
                return false;

            matchedViaUntaggedWindow = true;
            resolvedStartUt = captureUt;
            return true;
        }

        private static bool TryResolveTaggedScienceWindowStart(
            PendingScienceSubject subject,
            double defaultStartUT,
            double endUT,
            out double resolvedStartUt)
        {
            resolvedStartUt = defaultStartUT;
            double captureUt = subject.captureUT;
            if (double.IsNaN(captureUt) || double.IsInfinity(captureUt))
                return false;
            if (captureUt < 0.0)
                return false;
            if (captureUt == 0.0 && defaultStartUT > 0.0)
                return true;

            // #528: a tagged subject captured BEFORE the recording's start is stale
            // pre-start science (e.g. launchpad science gathered before Record was
            // pressed) whose capture tag drifted onto the later recording. Reject it:
            // it is not this recording's science.
            if (captureUt < defaultStartUT)
                return false;

            // BUG-A: a tagged subject captured AFTER the recording's trajectory window
            // is still owned by this recording. The recorder stayed live and kept
            // tagging captures for the whole flight, but on-rails time-warp phases
            // record no per-frame trajectory, so the recording's trajectory bounds can
            // end long before its last live capture (e.g. a Mun mission whose launch is
            // recorded, then time-warps to the Mun where the science/recovery fires).
            // The capture tag is authoritative ownership: keep the subject rather than
            // dropping legitimately earned science on the floor. The caller dates the row
            // at its capture UT; the resolved start is the end bound here.
            if (captureUt > endUT)
            {
                resolvedStartUt = endUT;
                return true;
            }

            resolvedStartUt = captureUt;
            return true;
        }

        private static bool IsScienceCaptureWithinRecordingWindow(
            double captureUt,
            double startUT,
            double endUT)
        {
            if (double.IsNaN(captureUt) || double.IsInfinity(captureUt))
                return false;
            if (captureUt < 0.0)
                return false;
            if (captureUt < startUT)
                return false;
            if (captureUt > endUT)
                return false;

            return true;
        }

        private static ScienceMethod ResolveScienceMethod(string reasonKey)
        {
            if (string.Equals(reasonKey, "VesselRecovery", StringComparison.Ordinal))
                return ScienceMethod.Recovered;

            return ScienceMethod.Transmitted;
        }

        // ================================================================
        // Per-type conversion helpers
        // ================================================================

        /// <summary>TechResearched -> ScienceSpending (nodeId=key, cost from detail).</summary>
        private static GameAction ConvertTechResearched(GameStateEvent evt, string recordingId)
        {
            float cost = 0f;
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out cost);

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ScienceSpending,
                RecordingId = recordingId,
                NodeId = evt.key,
                Cost = cost
            };
        }

        /// <summary>PartPurchased -> FundsSpending (part name=key, cost from detail).</summary>
        /// <remarks>
        /// #451: `cost=` is the charged amount and the only one read. The event also
        /// carries `entryCost=` for the raw stock unlock price as a diagnostic; bypass=true
        /// careers persist `cost=0;entryCost=<raw>` and reload as free purchases.
        /// </remarks>
        private static GameAction ConvertPartPurchased(GameStateEvent evt, string recordingId)
        {
            float cost = ParsePartPurchaseChargedCost(evt.detail);

            // DedupKey uses the part name so multiple part purchases at KSC (where
            // RecordingId is null) do not collide under GetActionKey. See #F in
            // career-earnings-bundle plan. Commit-path purchases have RecordingId set,
            // so DedupKey provides additional disambiguation there too (cheap).
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FundsSpending,
                RecordingId = recordingId,
                FundsSpent = cost,
                FundsSpendingSource = FundsSpendingSource.Other,
                DedupKey = evt.key ?? ""
            };
        }

        /// <summary>
        /// PartUpgradePurchased -> FundsSpending (source PartUpgrade, upgrade name = key,
        /// cost from <c>cost=</c>, the amount stock charged).
        /// </summary>
        private static GameAction ConvertPartUpgradePurchased(GameStateEvent evt, string recordingId)
        {
            float cost = 0f;
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out cost);
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FundsSpending,
                RecordingId = recordingId,
                FundsSpent = cost,
                FundsSpendingSource = FundsSpendingSource.PartUpgrade,
                DedupKey = evt.key ?? ""
            };
        }

        /// <summary>
        /// Parses the actual charged cost from a PartPurchased event detail: `cost=`, the
        /// amount stock charged (0 under bypass-entry-purchase). Shared by the converter guard
        /// and the Timeline legacy-collector skip so both agree on what counts as a free unlock.
        /// </summary>
        internal static float ParsePartPurchaseChargedCost(string detail)
        {
            string costStr = ExtractDetail(detail, "cost");
            float cost = 0f;
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out cost);
            return cost;
        }

        /// <summary>
        /// FacilityUpgraded -> FacilityUpgrade (facilityId=key, cost from detail, level from valueAfter).
        /// The recorder writes <c>cost=</c> from the UpgradeFacility scope
        /// (<see cref="FacilityUpgradeCapture"/>); an event with no detail (the scene-change
        /// poll, or one recorded before the capture existed) converts at cost 0.
        /// </summary>
        private static GameAction ConvertFacilityUpgraded(GameStateEvent evt, string recordingId)
        {
            float cost = 0f;
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out cost);

            // KSP facility levels are normalized 0-1 for stock's three tiers:
            // 0.0 = tier 1, 0.5 = tier 2, 1.0 = tier 3 (a mod's facility may have two).
            // GameAction.ToLevel is stored as the same 1-based tier number FacilitiesModule uses.
            int toLevel = StockFacilityLevels.LevelFromNormalized(evt.key, evt.valueAfter);
            bool clamped = false;
            if (toLevel < 1)
            {
                toLevel = 1;
                clamped = true;
            }

            int levelIndex, levelCount;
            ReadOwnFacilityLevel(evt.detail, out levelIndex, out levelCount);

            ParsekLog.Verbose(Tag,
                $"ConvertFacilityUpgraded: facility='{evt.key}' " +
                $"valueBefore={evt.valueBefore.ToString("R", IC)} " +
                $"valueAfter={evt.valueAfter.ToString("R", IC)} " +
                $"toLevel={toLevel.ToString(IC)} clamped={clamped.ToString(IC)} " +
                $"cost={cost.ToString("R", IC)} levels={levelCount.ToString(IC)}");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FacilityUpgrade,
                RecordingId = recordingId,
                FacilityId = evt.key,
                ToLevel = toLevel,
                FacilityLevelIndex = levelIndex,
                FacilityLevelCount = levelCount,
                FacilityCost = cost
            };
        }

        /// <summary>The level the recorder named on a building with its own number of levels
        /// (<see cref="StockFacilityLevels.BuildOwnLevelDetail"/>), else 0 and 0.</summary>
        private static void ReadOwnFacilityLevel(string detail, out int levelIndex, out int levelCount)
        {
            StockFacilityLevels.TryParseOwnLevel(
                ExtractDetail(detail, StockFacilityLevels.OwnLevelIndexKey),
                ExtractDetail(detail, StockFacilityLevels.OwnLevelCountKey),
                out levelIndex, out levelCount);
        }

        /// <summary>
        /// FacilityDowngraded -> a <see cref="GameActionType.FacilityUpgrade"/> level-change row to
        /// the lower tier, marked <see cref="GameAction.FacilityDowngrade"/>
        /// (FACILITY-DOWNGRADE-DEBIT-NOT-LEDGERED). Only an event the recorder stamped with
        /// <c>cost=</c> converts: that stamp is written inside stock's <c>DowngradeFacility</c>
        /// call (<see cref="FacilityUpgradeCapture"/>'s downgrade scope), the player's paid
        /// "Rebuild lvl N". An unstamped drop (the scene-change poll, a mod, Mission mode) has
        /// no stock debit behind it and stays informational: null.
        /// <para>Why the upgrade row type: the facility walk reads a FacilityUpgrade row as
        /// "this facility is at tier ToLevel from UT on" (<c>FacilitiesModule.ProcessUpgrade</c>
        /// assigns the level), the funds walk charges its FacilityCost, the KSC reconciler pairs
        /// it with a StructureConstruction debit, and the tombstone, patch and slot readers key
        /// on the facility and the level; a downgrade is all of those. The marker is read only
        /// where the word "upgrade" would be wrong: the description, the stock-screen
        /// reservation index, and the legacy upgrade-cost passes.</para>
        /// </summary>
        private static GameAction ConvertFacilityDowngraded(GameStateEvent evt, string recordingId)
        {
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr == null)
                return null;

            float cost = 0f;
            float.TryParse(costStr, NumberStyles.Float, IC, out cost);
            int toLevel = StockFacilityLevels.LevelFromNormalized(evt.key, evt.valueAfter);
            if (toLevel < 1)
                toLevel = 1;

            int levelIndex, levelCount;
            ReadOwnFacilityLevel(evt.detail, out levelIndex, out levelCount);

            ParsekLog.Verbose(Tag,
                $"ConvertFacilityDowngraded: facility='{evt.key}' " +
                $"valueBefore={evt.valueBefore.ToString("R", IC)} " +
                $"valueAfter={evt.valueAfter.ToString("R", IC)} " +
                $"toLevel={toLevel.ToString(IC)} cost={cost.ToString("R", IC)} levels={levelCount.ToString(IC)}");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FacilityUpgrade,
                RecordingId = recordingId,
                FacilityId = evt.key,
                ToLevel = toLevel,
                FacilityLevelIndex = levelIndex,
                FacilityLevelCount = levelCount,
                FacilityCost = cost,
                FacilityDowngrade = true
            };
        }

        /// <summary>BuildingDestroyed -> FacilityDestruction (buildingId=key).</summary>
        private static GameAction ConvertBuildingDestroyed(GameStateEvent evt, string recordingId)
        {
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FacilityDestruction,
                RecordingId = recordingId,
                FacilityId = evt.key
            };
        }

        /// <summary>BuildingRepaired -> FacilityRepair (buildingId=key, cost from detail).</summary>
        private static GameAction ConvertBuildingRepaired(GameStateEvent evt, string recordingId)
        {
            float cost = 0f;
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out cost);

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FacilityRepair,
                RecordingId = recordingId,
                FacilityId = evt.key,
                FacilityCost = cost
            };
        }

        /// <summary>CrewHired -> KerbalHire (name=key, cost/trait from detail).</summary>
        private static GameAction ConvertCrewHired(GameStateEvent evt, string recordingId)
        {
            string trait = ExtractDetail(evt.detail, "trait");

            float hireCost = 0f;
            string costStr = ExtractDetail(evt.detail, "cost");
            if (costStr != null)
                float.TryParse(costStr, NumberStyles.Float, IC, out hireCost);

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.KerbalHire,
                RecordingId = recordingId,
                KerbalName = evt.key,
                KerbalRole = trait,
                HireCost = hireCost
            };
        }

        /// <summary>
        /// CrewDismissed -> KerbalDismissal (name=key, trait from detail; design section 9.12.1).
        /// A nameless event has no kerbal to dismiss and converts to nothing.
        /// </summary>
        private static GameAction ConvertCrewDismissed(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(evt.key))
            {
                ParsekLog.Warn(Tag, "ConvertCrewDismissed: event names no kerbal - no row");
                return null;
            }
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.KerbalDismissal,
                RecordingId = recordingId,
                KerbalName = evt.key,
                KerbalRole = ExtractDetail(evt.detail, "trait")
            };
        }

        /// <summary>
        /// ContractAccepted -> ContractAccept (contractId=key, title/type/deadline/advance/penalties from detail).
        /// Detail: "title=...;deadlineAbsUT=...;type=...;funds=...;failFunds=...;failRep=..."
        /// (<c>type=</c> is omitted when stock gave none; the accept-time snapshot fills it).
        /// </summary>
        private static GameAction ConvertContractAccepted(GameStateEvent evt, string recordingId)
        {
            double deadlineUT = double.NaN;
            float advanceFunds = 0f;
            float acceptFee = 0f;
            float fundsPenalty = 0f;
            float repPenalty = 0f;
            long stockContractId = 0;
            string goalKey = null;
            string typeSource = "missing";
            string deadlineSource = "missing";

            string title = ExtractDetail(evt.detail, "title") ?? "";
            string contractType = ExtractDetail(evt.detail, "type");
            if (!string.IsNullOrEmpty(contractType))
                typeSource = "detail";

            // `deadlineAbsUT=` is an ABSOLUTE UT (stock Contract.DateDeadline); NaN means no
            // deadline.
            string absStr = ExtractDetail(evt.detail, "deadlineAbsUT");
            if (absStr != null)
            {
                if (absStr != "NaN")
                {
                    // The return value MUST be checked. TryParse zeroes its out parameter on
                    // failure, so ignoring it would turn an unparseable value into
                    // DeadlineUT = 0 - a deadline at UT zero, which persists permanently and
                    // then trips the implausibility guard on every walk. Leave NaN (no
                    // deadline) and say so.
                    double parsedAbs;
                    if (double.TryParse(absStr, NumberStyles.Float, IC, out parsedAbs))
                    {
                        deadlineUT = parsedAbs;
                        deadlineSource = "detail-absolute";
                    }
                    else
                    {
                        deadlineSource = "detail-absolute-unparseable";
                    }
                }
                else
                {
                    deadlineSource = "detail-absolute-none";
                }
            }

            string advanceStr = ExtractDetail(evt.detail, "funds");
            if (advanceStr != null)
                float.TryParse(advanceStr, NumberStyles.Float, IC, out advanceFunds);

            string feeStr = ExtractDetail(evt.detail, GameStateRecorder.AcceptFeeDetailKey);
            if (feeStr != null)
                float.TryParse(feeStr, NumberStyles.Float, IC, out acceptFee);

            string failFundsStr = ExtractDetail(evt.detail, "failFunds");
            if (failFundsStr != null)
                float.TryParse(failFundsStr, NumberStyles.Float, IC, out fundsPenalty);

            string failRepStr = ExtractDetail(evt.detail, "failRep");
            if (failRepStr != null)
                float.TryParse(failRepStr, NumberStyles.Float, IC, out repPenalty);

            // Design 3.15 step 8: stock's uniqueness id.
            string cidStr = ExtractDetail(evt.detail, GameStateRecorder.ContractStockIdDetailKey);
            if (cidStr != null)
                long.TryParse(cidStr, NumberStyles.Integer, IC, out stockContractId);

            // Owner ruling 2026-10-27: the goal key of a once-per-career goal.
            string goalStr = ExtractDetail(evt.detail, GameStateRecorder.ContractGoalKeyDetailKey);
            if (!string.IsNullOrEmpty(goalStr))
                goalKey = goalStr;

            if (string.IsNullOrEmpty(contractType))
            {
                ConfigNode snapshot = GameStateStore.GetContractSnapshot(evt.key);
                if (snapshot != null)
                {
                    contractType = snapshot.GetValue("type");
                    if (!string.IsNullOrEmpty(contractType))
                        typeSource = "snapshot";
                }
            }

            ParsekLog.Verbose(Tag,
                $"ConvertContractAccepted: " +
                $"contractId='{evt.key}' title='{title}' type='{contractType ?? ""}' " +
                $"typeSource={typeSource} deadlineAbsUT={deadlineUT.ToString("R", IC)} " +
                $"deadlineSource={deadlineSource} advance={advanceFunds} " +
                (acceptFee > 0f ? $"fee={acceptFee.ToString("R", IC)} " : "") +
                $"failFunds={fundsPenalty} failRep={repPenalty} stockContractId={stockContractId.ToString(IC)} " +
                $"goal={goalKey ?? "(none)"}");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ContractAccept,
                RecordingId = recordingId,
                ContractId = evt.key,
                ContractTitle = title,
                ContractType = contractType,
                DeadlineUT = deadlineUT,
                AdvanceFunds = advanceFunds,
                AcceptFeeCharged = acceptFee,
                FundsPenalty = fundsPenalty,
                RepPenalty = repPenalty,
                ContractStockId = stockContractId,
                ContractGoalKey = goalKey
            };
        }

        /// <summary>
        /// The contract title a ContractCompleted / Failed / Cancelled event's detail carries
        /// (<c>title=...;</c>, written by the recorder since the outcome events existed), or
        /// null when absent or empty. Stored on the outcome action so its Timeline row names
        /// the contract even when the accept is not in the ledger (a contract accepted
        /// before Parsek was installed). Additive: older rows without it still resolve by
        /// contract id (<see cref="GameActionDisplay.BuildContractAcceptIndex"/>).
        /// </summary>
        internal static string ExtractOutcomeContractTitle(string detail)
        {
            string title = ExtractDetail(detail, "title");
            return string.IsNullOrEmpty(title) ? null : title;
        }

        /// <summary>ContractCompleted -> ContractComplete (contractId=key, rewards from detail).</summary>
        private static GameAction ConvertContractCompleted(GameStateEvent evt, string recordingId)
        {
            float fundsReward = 0f;
            float repReward = 0f;
            float sciReward = 0f;

            string fundsStr = ExtractDetail(evt.detail, "fundsReward");
            if (fundsStr != null)
                float.TryParse(fundsStr, NumberStyles.Float, IC, out fundsReward);

            string repStr = ExtractDetail(evt.detail, "repReward");
            if (repStr != null)
                float.TryParse(repStr, NumberStyles.Float, IC, out repReward);

            string sciStr = ExtractDetail(evt.detail, "sciReward");
            if (sciStr != null)
                float.TryParse(sciStr, NumberStyles.Float, IC, out sciReward);

            if (fundsReward == 0f && repReward == 0f && sciReward == 0f)
                ParsekLog.Warn(Tag,
                    $"ConvertContractCompleted: all rewards are 0 for contract '{evt.key}' — detail may lack reward fields");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ContractComplete,
                RecordingId = recordingId,
                ContractId = evt.key,
                ContractTitle = ExtractOutcomeContractTitle(evt.detail),
                FundsReward = fundsReward,
                RepReward = repReward,
                ScienceReward = sciReward
            };
        }

        /// <summary>
        /// ContractParameterCompleted -> ContractParameterComplete (contractId=key, parameter id
        /// and rewards from detail). Refuses an event with no parameter id: the walk credits a
        /// parameter once per (contract, parameter), so an id-less row would collide.
        /// </summary>
        private static GameAction ConvertContractParameterCompleted(GameStateEvent evt, string recordingId)
        {
            string parameterId = ExtractDetail(evt.detail, "paramId");
            if (string.IsNullOrEmpty(evt.key) || string.IsNullOrEmpty(parameterId))
            {
                ParsekLog.Warn(Tag,
                    $"ConvertContractParameterCompleted: contract '{evt.key ?? "(null)"}' has no " +
                    (string.IsNullOrEmpty(evt.key) ? "contract id" : "parameter id") + " - skipping");
                return null;
            }

            float fundsReward = ParseDetailFloat(evt.detail, "fundsReward");
            float repReward = ParseDetailFloat(evt.detail, "repReward");
            float sciReward = ParseDetailFloat(evt.detail, "sciReward");

            if (fundsReward == 0f && repReward == 0f && sciReward == 0f)
                ParsekLog.Warn(Tag,
                    $"ConvertContractParameterCompleted: all rewards are 0 for contract '{evt.key}' param={parameterId} " +
                    "- detail may lack reward fields");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ContractParameterComplete,
                RecordingId = recordingId,
                ContractId = evt.key,
                ContractParameterId = parameterId,
                ContractTitle = ExtractOutcomeContractTitle(evt.detail),
                FundsReward = fundsReward,
                RepReward = repReward,
                ScienceReward = sciReward
            };
        }

        /// <summary>ContractFailed -> ContractFail (contractId=key, penalties from detail).</summary>
        private static GameAction ConvertContractFailed(GameStateEvent evt, string recordingId)
        {
            float fundsPenalty = 0f;
            float repPenalty = 0f;

            string fundsStr = ExtractDetail(evt.detail, "fundsPenalty");
            if (fundsStr != null)
                float.TryParse(fundsStr, NumberStyles.Float, IC, out fundsPenalty);

            string repStr = ExtractDetail(evt.detail, "repPenalty");
            if (repStr != null)
                float.TryParse(repStr, NumberStyles.Float, IC, out repPenalty);

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ContractFail,
                RecordingId = recordingId,
                ContractId = evt.key,
                ContractTitle = ExtractOutcomeContractTitle(evt.detail),
                FundsPenalty = fundsPenalty,
                RepPenalty = repPenalty
            };
        }

        /// <summary>
        /// True when a ContractCancelled event's detail marks stock's OfferExpired end of an
        /// Active contract (<c>ended=requirements</c>, written by
        /// <see cref="GameStateRecorder.BuildContractRequirementsLostDetail"/>).
        /// </summary>
        internal static bool IsContractRequirementsLostDetail(string detail)
        {
            return string.Equals(
                ExtractDetail(detail, GameStateRecorder.ContractRequirementsLostDetailKey),
                GameStateRecorder.ContractRequirementsLostDetailValue,
                StringComparison.Ordinal);
        }

        /// <summary>ContractCancelled -> ContractCancel (contractId=key, penalties from detail;
        /// a requirements-lost end carries no penalty and sets
        /// <see cref="GameAction.ContractRequirementsLost"/>).</summary>
        private static GameAction ConvertContractCancelled(GameStateEvent evt, string recordingId)
        {
            float fundsPenalty = 0f;
            float repPenalty = 0f;

            string fundsStr = ExtractDetail(evt.detail, "fundsPenalty");
            if (fundsStr != null)
                float.TryParse(fundsStr, NumberStyles.Float, IC, out fundsPenalty);

            string repStr = ExtractDetail(evt.detail, "repPenalty");
            if (repStr != null)
                float.TryParse(repStr, NumberStyles.Float, IC, out repPenalty);

            bool requirementsLost = IsContractRequirementsLostDetail(evt.detail);
            if (requirementsLost)
            {
                // Stock's OfferExpired end of an Active contract charges nothing.
                fundsPenalty = 0f;
                repPenalty = 0f;
            }

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ContractCancel,
                RecordingId = recordingId,
                ContractId = evt.key,
                ContractTitle = ExtractOutcomeContractTitle(evt.detail),
                FundsPenalty = fundsPenalty,
                RepPenalty = repPenalty,
                ContractRequirementsLost = requirementsLost
            };
        }

        /// <summary>
        /// MilestoneAchieved -> MilestoneAchievement (milestoneId=key, funds/rep/sci from detail).
        /// Rewards may be 0 if not available from the ProgressNode.
        /// </summary>
        internal static GameAction ConvertMilestoneAchieved(GameStateEvent evt, string recordingId)
        {
            float fundsAwarded = 0f;
            float repAwarded = 0f;
            float sciAwarded = 0f;

            string fundsStr = ExtractDetail(evt.detail, "funds");
            if (fundsStr != null)
                float.TryParse(fundsStr, NumberStyles.Float, IC, out fundsAwarded);

            string repStr = ExtractDetail(evt.detail, "rep");
            if (repStr != null)
                float.TryParse(repStr, NumberStyles.Float, IC, out repAwarded);

            // Milestone science reward (e.g. Kerbin/Science FirstLaunch grants ~2 sci).
            // Previously dropped at convert time — ScienceModule.ProcessMilestoneScienceReward
            // now consumes this on the effective (first-reached) copy of the action.
            string sciStr = ExtractDetail(evt.detail, "sci");
            if (sciStr != null)
                float.TryParse(sciStr, NumberStyles.Float, IC, out sciAwarded);

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.MilestoneAchievement,
                RecordingId = recordingId,
                MilestoneId = evt.key,
                MilestoneFundsAwarded = fundsAwarded,
                MilestoneRepAwarded = repAwarded,
                MilestoneScienceAwarded = sciAwarded,
                MilestoneRecordThresholds = ParseMilestoneRecordThresholds(evt.detail),
                MilestoneRecordBand = ParseMilestoneRecordBand(evt.detail)
            };
        }

        /// <summary>
        /// Detail key naming the world-record thresholds a MilestoneAchieved event crossed
        /// (<see cref="GameAction.MilestoneRecordBand"/>, <see cref="RecordThresholdBand"/>).
        /// Written by <see cref="GameStateRecorder.BuildMilestoneDetail(double, float, double, int, string)"/>
        /// on world-record events only.
        /// </summary>
        internal const string MilestoneRecordBandDetailKey = "band";

        /// <summary>
        /// Pure: the threshold list a milestone event detail names, or null when it names none
        /// (absent, the incomplete marker, or malformed: the row then counts by position).
        /// </summary>
        internal static List<RecordThresholdCredit> ParseMilestoneRecordBand(string detail)
        {
            string raw = ExtractDetail(detail, MilestoneRecordBandDetailKey);
            var state = RecordThresholdBand.Parse(raw, out List<RecordThresholdCredit> band, out bool malformed);
            if (malformed)
            {
                // Rate-limited per value: the recorder re-parses a scope's detail on every
                // coalesced award, which can be every frame.
                ParsekLog.WarnRateLimited(Tag, "record-band-malformed-" + raw,
                    $"ParseMilestoneRecordBand: malformed {MilestoneRecordBandDetailKey}='{raw}' " +
                    "in milestone detail - its thresholds are derived from the count");
            }
            return state == RecordThresholdBand.ParseState.Listed ? band : null;
        }

        /// <summary>
        /// Detail key carrying how many world-record reward thresholds a MilestoneAchieved
        /// event stands for (<see cref="GameAction.MilestoneRecordThresholds"/>). Written by
        /// <see cref="GameStateRecorder.BuildMilestoneDetail(double, float, double, int)"/>
        /// only when not 1.
        /// </summary>
        internal const string MilestoneRecordThresholdsDetailKey = "thresholds";

        /// <summary>
        /// Pure: the world-record threshold count a milestone event detail carries. Absent
        /// (every one-shot milestone, a record seed with one threshold, and every event an
        /// older build wrote) or malformed reads 1, the count a row had before the key
        /// existed.
        /// </summary>
        internal static int ParseMilestoneRecordThresholds(string detail)
        {
            string raw = ExtractDetail(detail, MilestoneRecordThresholdsDetailKey);
            if (raw == null)
                return 1;
            if (int.TryParse(raw, NumberStyles.Integer, IC, out int parsed) && parsed >= 0)
                return parsed;
            ParsekLog.Warn(Tag,
                $"ParseMilestoneRecordThresholds: malformed {MilestoneRecordThresholdsDetailKey}='{raw}' " +
                "in milestone detail - reading it as 1 threshold");
            return 1;
        }

        /// <summary>KerbalRescued -> KerbalRescue (name=key, trait from detail).</summary>
        private static GameAction ConvertKerbalRescued(GameStateEvent evt, string recordingId)
        {
            string trait = ExtractDetail(evt.detail, "trait");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.KerbalRescue,
                RecordingId = recordingId,
                KerbalName = evt.key,
                KerbalRole = trait
            };
        }

        /// <summary>
        /// ExperienceGained -> KerbalExperience. <c>evt.key</c> is the kerbal name and the
        /// <c>entries</c> detail field carries the encoded career-log entry set.
        ///
        /// <para>
        /// Returns null when the row carries no entries: an XP action with an empty set has
        /// nothing to re-assert, and emitting it would put a permanently inert row in every
        /// recovery's ledger slice.
        /// </para>
        /// </summary>
        private static GameAction ConvertExperienceGained(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(evt.key))
            {
                ParsekLog.Warn(Tag,
                    "ExperienceGained event has no kerbal name — skipping");
                return null;
            }

            string entries = ExtractDetail(evt.detail, "entries");
            if (string.IsNullOrEmpty(entries))
                return null;

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.KerbalExperience,
                RecordingId = recordingId,
                KerbalName = evt.key,
                KerbalRole = ExtractDetail(evt.detail, "trait"),
                KerbalCareerEntries = entries
            };
        }

        /// <summary>
        /// MilestoneKindAdded -> MilestoneKindAchieved (todo REPLAY-MANNED-UPGRADE-LOST).
        /// <c>evt.key</c> is the qualified milestone id, the <c>kind</c> detail field
        /// "manned" or "unmanned". Returns null for an event naming no milestone or another
        /// kind. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertMilestoneKindAdded(GameStateEvent evt, string recordingId)
        {
            string kind = ExtractDetail(evt.detail, "kind");
            if (string.IsNullOrEmpty(evt.key)
                || (kind != MilestoneNodeDetails.Manned && kind != MilestoneNodeDetails.Unmanned))
            {
                ParsekLog.Warn(Tag,
                    $"MilestoneKindAdded event key='{evt.key ?? ""}' kind='{kind ?? ""}' is not a milestone kind - skipping");
                return null;
            }
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.MilestoneKindAchieved,
                RecordingId = recordingId,
                MilestoneId = evt.key,
                MilestoneKind = kind
            };
        }

        /// <summary>
        /// MilestoneRecordReached -> MilestoneRecordReached (todo REPLAY-RECORD-UNPAID-REACH-LOST).
        /// <c>evt.key</c> is a world-record milestone id, the <c>record</c> detail field the
        /// unpaid record value (InvariantCulture). Returns null for an event naming no world
        /// record or carrying no positive finite value. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertMilestoneRecordReached(GameStateEvent evt, string recordingId)
        {
            string raw = ExtractDetail(evt.detail, "record");
            double value;
            if (string.IsNullOrEmpty(evt.key)
                || !MilestonesModule.IsRepeatableWorldRecordMilestone(evt.key)
                || raw == null
                || !double.TryParse(raw, NumberStyles.Float, IC, out value)
                || double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
            {
                ParsekLog.Warn(Tag,
                    $"MilestoneRecordReached event key='{evt.key ?? ""}' record='{raw ?? ""}' is not an unpaid world record - skipping");
                return null;
            }
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.MilestoneRecordReached,
                RecordingId = recordingId,
                MilestoneId = evt.key,
                MilestoneRecordReach = value
            };
        }

        /// <summary>
        /// ModProgressMade -> ModProgress (todo MOD-PROGRESS-RETURNS-ON-ITS-DATE). Null for an
        /// event naming no mod, no subject or no payload. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertModProgressMade(GameStateEvent evt, string recordingId)
        {
            string key = evt.key ?? "";
            int slash = key.IndexOf('/');
            string payload = ExtractDetail(evt.detail, "payload");
            if (slash <= 0 || slash == key.Length - 1 || string.IsNullOrEmpty(payload))
            {
                ParsekLog.Warn(Tag,
                    $"ModProgressMade event key='{key}' names no mod, no subject or no payload - skipping");
                return null;
            }
            string label = ExtractDetail(evt.detail, "label");
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ModProgress,
                RecordingId = recordingId,
                ModId = key.Substring(0, slash),
                ModSubject = key.Substring(slash + 1),
                ModPayload = payload,
                ModProgressClear = ExtractDetail(evt.detail, "clear") == "1",
                ModLabel = string.IsNullOrEmpty(label) ? null : label
            };
        }

        /// <summary>
        /// Pure: the <see cref="GameStateEventType.VesselDestroyed"/> event for the ship
        /// <paramref name="lostRecordingId"/> left in the world, untagged (the emitter tags it to
        /// the flight that did it). <see cref="ConvertVesselDestroyed"/> reads it back.
        /// <paramref name="crewRespawns"/>, <paramref name="crewRespawnSeconds"/> and
        /// <paramref name="lostCrew"/> are the row's crew stamp (<see cref="GameAction.CrewRespawns"/>).
        /// </summary>
        internal static GameStateEvent BuildVesselDestroyedEvent(
            double ut, string lostRecordingId, uint pid, string guid, string vesselName,
            bool? crewRespawns = null, double crewRespawnSeconds = double.NaN, string lostCrew = null)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.VesselDestroyed,
                key = lostRecordingId,
                detail = "pid=" + pid.ToString(IC) + ";guid=" + (guid ?? "")
                    + ";vessel=" + (vesselName ?? "").Replace(';', ',')
                    + (crewRespawns.HasValue
                        ? ";crewRespawn=" + crewRespawns.Value + ";crewRespawnSec="
                            + crewRespawnSeconds.ToString("R", IC) + ";lostCrew=" + (lostCrew ?? "").Replace(';', ',')
                        : ""),
            };
        }

        /// <summary>
        /// VesselDestroyed -> VesselDestroyed: <c>evt.key</c> is the lost ship's own recording,
        /// <paramref name="recordingId"/> the flight that destroyed it. Returns null for an event
        /// that names no lost recording. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertVesselDestroyed(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(evt.key))
            {
                ParsekLog.Warn(Tag, "VesselDestroyed event names no lost recording - skipping");
                return null;
            }
            uint.TryParse(ExtractDetail(evt.detail, "pid"), NumberStyles.Integer, IC, out uint pid);
            bool stamped = bool.TryParse(ExtractDetail(evt.detail, "crewRespawn"), out bool crewRespawns);
            string lostCrew = stamped ? ExtractDetail(evt.detail, "lostCrew") : null;
            return new GameAction
            {
                CrewRespawns = stamped ? crewRespawns : (bool?)null,
                CrewRespawnSeconds = stamped && double.TryParse(ExtractDetail(evt.detail, "crewRespawnSec"),
                    NumberStyles.Float, IC, out double respawnSeconds) ? respawnSeconds : double.NaN,
                LostCrew = string.IsNullOrEmpty(lostCrew) ? null : lostCrew,
                UT = evt.ut,
                Type = GameActionType.VesselDestroyed,
                RecordingId = recordingId,
                LostRecordingId = evt.key,
                LostVesselGuid = ExtractDetail(evt.detail, "guid"),
                RecoveredVesselPid = pid,
                RecoveredVesselName = ExtractDetail(evt.detail, "vessel"),
            };
        }

        /// <summary>
        /// Pure: <see cref="BuildVesselDestroyedEvent"/> for a ship that lost
        /// <paramref name="lostPartUids"/> and stands on; <paramref name="lostCrew"/> died in them.
        /// </summary>
        internal static GameStateEvent BuildVesselDamagedEvent(
            double ut, string lostRecordingId, uint pid, string guid, string vesselName,
            IReadOnlyList<uint> lostPartUids,
            bool? crewRespawns = null, double crewRespawnSeconds = double.NaN, string lostCrew = null)
        {
            GameStateEvent evt = BuildVesselDestroyedEvent(
                ut, lostRecordingId, pid, guid, vesselName, crewRespawns, crewRespawnSeconds, lostCrew);
            evt.eventType = GameStateEventType.VesselDamaged;
            var parts = new string[lostPartUids?.Count ?? 0];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = lostPartUids[i].ToString(IC);
            evt.detail += ";parts=" + string.Join(",", parts);
            return evt;
        }

        /// <summary>
        /// VesselDamaged -> VesselDamaged, as <see cref="ConvertVesselDestroyed"/>. Null also for an
        /// event that names no lost part. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertVesselDamaged(GameStateEvent evt, string recordingId)
        {
            var parts = new List<uint>();
            foreach (string raw in (ExtractDetail(evt.detail, "parts") ?? "").Split(','))
                if (uint.TryParse(raw, NumberStyles.None, IC, out uint uid) && uid != 0u)
                    parts.Add(uid);
            if (string.IsNullOrEmpty(evt.key) || parts.Count == 0)
            {
                ParsekLog.Warn(Tag,
                    $"VesselDamaged event key='{evt.key ?? ""}' names no ship's recording or no lost part - skipping");
                return null;
            }
            GameAction row = ConvertVesselDestroyed(evt, recordingId);
            row.Type = GameActionType.VesselDamaged;
            row.LostPartUids = parts;
            return row;
        }

        /// <summary>
        /// ResourceScanCompleted -> ResourceScanUnlocked. <c>evt.key</c> is the body name and
        /// the <c>biome</c> detail field names the biome of a surface-scanner unlock (absent
        /// for a whole-body orbital survey). Returns null for a nameless event: a row with no
        /// body would re-apply nothing. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertResourceScanCompleted(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(evt.key))
            {
                ParsekLog.Warn(Tag,
                    "ResourceScanCompleted event has no body name - skipping");
                return null;
            }

            string biome = ExtractDetail(evt.detail, "biome");
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ResourceScanUnlocked,
                RecordingId = recordingId,
                ScanBodyName = evt.key,
                ScanBiomeName = string.IsNullOrEmpty(biome) ? null : biome
            };
        }

        /// <summary>
        /// ScienceLabCredited -> ScienceLabEarning. The credit is the event's pool delta;
        /// <c>evt.key</c> <c>VesselRecovery</c> marks the recovery payout, anything else a
        /// transmission. A <c>survey</c> detail field marks an orbital survey's bonus and
        /// becomes the row's <c>ScanBodyName</c>. Returns null for a non-positive credit (nothing to re-apply).
        /// This is the ONE science-earning channel fed from a pool delta: the lab credits
        /// with no subject, so <see cref="ConvertScienceSubjects"/> never sees it and the
        /// paired <see cref="GameStateEventType.ScienceChanged"/> stays dropped, which is
        /// what keeps the two from double counting. Internal static for testability.
        /// </summary>
        internal static GameAction ConvertScienceLabCredited(GameStateEvent evt, string recordingId)
        {
            double credit = evt.valueAfter - evt.valueBefore;
            if (!(credit > 0.0))
            {
                ParsekLog.Verbose(Tag,
                    $"ConvertScienceLabCredited: non-positive credit={credit.ToString("R", IC)} " +
                    $"at UT={evt.ut.ToString("F1", IC)} - skipping");
                return null;
            }

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ScienceLabEarning,
                RecordingId = recordingId,
                ScienceAwarded = (float)credit,
                Method = string.Equals(evt.key, "VesselRecovery", StringComparison.Ordinal)
                    ? ScienceMethod.Recovered
                    : ScienceMethod.Transmitted,
                ScanBodyName = NullIfEmpty(ExtractDetail(evt.detail, "survey")),
                LabPartId = uint.TryParse(ExtractDetail(evt.detail, "lab"), NumberStyles.None, IC, out uint lab)
                    ? lab : 0u,
            };
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>
        /// StrategyActivated -> StrategyActivate. <c>StrategyId</c> comes from
        /// <c>evt.key</c> (strategy config Name). <c>Commitment</c> parses the
        /// <c>factor</c> detail field; <c>SourceResource</c> / <c>TargetResource</c>
        /// parse the recorder-emitted <c>source</c> / <c>target</c> detail fields so
        /// the Actions/Timeline/Career State UI preserves the real strategy flow.
        /// Setup costs parse from <c>setupFunds</c>, <c>setupSci</c>, and
        /// <c>setupRep</c> so the action carries all three setup resources through
        /// conversion, save/load, recalculation, and KSC reconciliation.
        /// Internal static for testability.
        /// </summary>
        internal static GameAction ConvertStrategyActivated(GameStateEvent evt, string recordingId)
        {
            float factor = ParseDetailFloat(evt.detail, "factor");
            StrategyResource sourceResource = ParseStrategyResource(
                ExtractDetail(evt.detail, "source"),
                StrategyResource.Funds);
            StrategyResource targetResource = ParseStrategyResource(
                ExtractDetail(evt.detail, "target"),
                StrategyResource.Funds);
            float setupFunds = ParseDetailFloat(evt.detail, "setupFunds");
            float setupSci = ParseDetailFloat(evt.detail, "setupSci");
            float setupRep = ParseDetailFloat(evt.detail, "setupRep");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.StrategyActivate,
                RecordingId = recordingId,
                StrategyId = evt.key,
                SourceResource = sourceResource,
                TargetResource = targetResource,
                Commitment = factor,
                SetupCost = setupFunds,
                SetupScienceCost = setupSci,
                SetupReputationCost = setupRep
            };
        }

        /// <summary>
        /// StrategyDeactivated -> StrategyDeactivate (#439 Phase A). Carries only the
        /// StrategyId; the deactivate action has no resource flow and the classifier
        /// maps it to <see cref="KscActionExpectationClassifier.KscReconcileClass.NoResourceImpact"/>.
        /// Internal static for testability.
        /// </summary>
        internal static GameAction ConvertStrategyDeactivated(GameStateEvent evt, string recordingId)
        {
            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.StrategyDeactivate,
                RecordingId = recordingId,
                StrategyId = evt.key
            };
        }

        /// <summary>
        /// Converts the funds OUTPUT leg of a stock CurrencyExchanger strategy
        /// (Bail-Out Grant) into a <see cref="GameActionType.FundsEarning"/> with
        /// <see cref="FundsEarningSource.Strategy"/>. KSP credits funds directly under
        /// <c>TransactionReasons.StrategyOutput</c> (stored as a FundsChanged event keyed
        /// by reason); no other channel captures it, and the strategy's own InitialCost*
        /// setup cost is zero. Funds are linear, so the actual gained amount is carried
        /// straight through. Returns null for any other FundsChanged reason (those flow
        /// through their dedicated channels or are intentionally dropped). Internal static
        /// for testability.
        /// </summary>
        internal static GameAction ConvertStrategyExchangeFunds(GameStateEvent evt, string recordingId)
        {
            if (!string.Equals(evt.key, StrategyOutputReasonKey, StringComparison.Ordinal))
                return null;

            double delta = evt.valueAfter - evt.valueBefore;
            if (delta <= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ConvertStrategyExchangeFunds: non-positive StrategyOutput delta=" +
                    $"{delta.ToString("R", IC)} at UT={evt.ut.ToString("F1", IC)} — skipping");
                return null;
            }

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.FundsEarning,
                RecordingId = recordingId,
                FundsAwarded = (float)delta,
                FundsSource = FundsEarningSource.Strategy
            };
        }

        /// <summary>
        /// Converts the reputation INPUT leg of a stock CurrencyExchanger strategy
        /// (Bail-Out Grant) into a <see cref="GameActionType.ReputationPenalty"/> with
        /// <see cref="ReputationPenaltySource.Strategy"/>. KSP subtracts reputation
        /// directly under <c>TransactionReasons.StrategyInput</c>, ALREADY through the
        /// granular curve, so the recorded delta is the actual post-curve change.
        /// <c>NominalPenalty</c> carries that actual magnitude and
        /// <see cref="ReputationModule"/> applies it without re-curving (avoiding a double
        /// curve). Returns null for any other ReputationChanged reason. Internal static for
        /// testability.
        /// </summary>
        internal static GameAction ConvertStrategyExchangeReputation(GameStateEvent evt, string recordingId)
        {
            if (!string.Equals(evt.key, StrategyInputReasonKey, StringComparison.Ordinal))
                return null;

            double delta = evt.valueAfter - evt.valueBefore;
            if (delta >= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ConvertStrategyExchangeReputation: non-negative StrategyInput delta=" +
                    $"{delta.ToString("R", IC)} at UT={evt.ut.ToString("F1", IC)} — skipping");
                return null;
            }

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ReputationPenalty,
                RecordingId = recordingId,
                NominalPenalty = (float)(-delta), // positive magnitude (already post-curve)
                RepPenaltySource = ReputationPenaltySource.Strategy
            };
        }

        /// <summary>
        /// Converts stock's declined-contract reputation loss into a
        /// <see cref="GameActionType.ReputationPenalty"/> with
        /// <see cref="ReputationPenaltySource.ContractDecline"/>. Stock
        /// <c>Contract.Decline</c> calls
        /// <c>Reputation.AddReputation(-Career.RepLossDeclined, ContractDecline)</c> when
        /// the setting is above zero; <c>AddReputation</c> runs the value through the
        /// granular reputation curve, so the recorded delta is the ACTUAL post-curve loss
        /// (Hard's 3 at a high pool subtracts more than 3). <c>NominalPenalty</c> carries
        /// that magnitude and <see cref="ReputationModule"/> applies it without re-curving,
        /// exactly like the other two captured-from-the-event sources (Strategy,
        /// KerbalDeath). A zero setting makes stock skip the call, so no event and no row.
        /// Internal static for testability.
        /// </summary>
        internal static GameAction ConvertContractDeclineReputation(GameStateEvent evt, string recordingId)
        {
            if (!string.Equals(evt.key, ContractDeclineReasonKey, StringComparison.Ordinal))
                return null;

            double delta = evt.valueAfter - evt.valueBefore;
            if (delta >= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ConvertContractDeclineReputation: non-negative ContractDecline delta=" +
                    $"{delta.ToString("R", IC)} at UT={evt.ut.ToString("F1", IC)} - skipping");
                return null;
            }

            ParsekLog.Verbose(Tag,
                $"ConvertContractDeclineReputation: penalty={(-delta).ToString("R", IC)} " +
                $"(post-curve) at UT={evt.ut.ToString("F1", IC)} recordingId={recordingId ?? "(none)"}");

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.ReputationPenalty,
                RecordingId = recordingId,
                NominalPenalty = (float)(-delta), // positive magnitude (already post-curve)
                RepPenaltySource = ReputationPenaltySource.ContractDecline
            };
        }

        /// <summary>
        /// Converts the science INPUT leg of a stock <c>Strategies.CurrencyExchanger</c>
        /// (the EXCHANGER family: <c>researchIPsellout</c>, Bail-Out Grant) into a
        /// <see cref="GameActionType.StrategyScienceDebit"/>. KSP subtracts the science
        /// directly under <c>TransactionReasons.StrategyInput</c>; the strategy moved it
        /// OUT of the pool and KSP has ALREADY applied it, so
        /// <see cref="ScienceModule"/> replays the row as an unconditional debit and
        /// never re-derives or re-caps it. <see cref="GameAction.Cost"/> carries the
        /// positive magnitude.
        ///
        /// <para>Keyed on <c>StrategyInput</c> ONLY, exactly as
        /// <see cref="ConvertStrategyExchangeFunds"/> keys on <c>StrategyOutput</c> only.
        /// Every other ScienceChanged reason (ScienceTransmission, VesselRecovery,
        /// RnDTechResearch, StrategySetup) still returns null, so
        /// <see cref="ConvertScienceSubjects"/> keeps sole ownership of science
        /// EARNINGS - the double-count hazard the skipped-types comment warns about.
        /// Internal static for testability.</para>
        ///
        /// <para>NOT the <c>Strategies.Effects.CurrencyConverter</c> family (Patents
        /// Licensing and 7 siblings). Those mutate a <c>CurrencyModifierQuery</c> in
        /// place and never produce a <c>StrategyInput</c> event, so this converter is
        /// structurally blind to them; they are captured instead by the query-family
        /// door, <c>GameStateRecorder.OnCurrencyModified</c> ->
        /// <c>StrategyConversionCapture</c> ->
        /// <c>LedgerOrchestrator.OnStrategyCurrencyConversion</c>. The rows it writes
        /// carry <see cref="StrategyConversionSource.Converter"/>.</para>
        /// </summary>
        internal static GameAction ConvertStrategyExchangeScience(GameStateEvent evt, string recordingId)
        {
            if (!string.Equals(evt.key, StrategyInputReasonKey, StringComparison.Ordinal))
                return null;

            double delta = evt.valueAfter - evt.valueBefore;
            if (delta >= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ConvertStrategyExchangeScience: non-negative StrategyInput delta=" +
                    $"{delta.ToString("R", IC)} at UT={evt.ut.ToString("F1", IC)} - skipping");
                return null;
            }

            return new GameAction
            {
                UT = evt.ut,
                Type = GameActionType.StrategyScienceDebit,
                RecordingId = recordingId,
                Cost = (float)(-delta) // positive magnitude (already removed from the pool)
            };
        }

        // ================================================================
        // Detail extraction helper
        // ================================================================

        /// <summary>
        /// Extracts a named field from a semicolon-separated detail string.
        /// Format: "key1=value1;key2=value2;...". Returns null if the key is not found.
        /// Delegates to <see cref="GameStateEventDisplay.ExtractDetailField"/> which handles
        /// the parsing logic.
        /// </summary>
        private static string ExtractDetail(string detail, string key)
        {
            return GameStateEventDisplay.ExtractDetailField(detail, key);
        }

        private static float ParseDetailFloat(string detail, string key)
        {
            float value = 0f;
            string raw = ExtractDetail(detail, key);
            if (raw != null)
                float.TryParse(raw, NumberStyles.Float, IC, out value);
            return value;
        }

        private static StrategyResource ParseStrategyResource(
            string rawValue,
            StrategyResource fallback)
        {
            StrategyResource resource;
            if (string.IsNullOrEmpty(rawValue))
                return fallback;

            if (Enum.TryParse(rawValue, true, out resource)
                && Enum.IsDefined(typeof(StrategyResource), resource))
                return resource;

            int numericValue;
            if (int.TryParse(rawValue, NumberStyles.Integer, IC, out numericValue)
                && Enum.IsDefined(typeof(StrategyResource), numericValue))
                return (StrategyResource)numericValue;

            return fallback;
        }
    }
}
