using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Helper for pairing vessel-recovery callbacks with FundsChanged(VesselRecovery).
    /// Kept behind LedgerOrchestrator wrappers so external call sites stay stable.
    /// </summary>
    internal static class LedgerRecoveryFundsPairing
    {
        private const string Tag = "LedgerOrchestrator";
        private const double LegacyRecoveryActionAmountTolerance = 0.01;

        private struct PendingRecoveryFundsRequest
        {
            public double Ut;
            public RecoveredVesselIdentity Identity;
            public bool Quick;
            public VesselType VesselType;
            public RecoveryPayoutContext PayoutContext;
            /// <summary>The persistentId of a debris vessel whose request was deferred only
            /// because its callback fired inside stock's own recovery dispatch for it
            /// (<see cref="RecoveryDispatchScope"/>), else 0. Such a request is dropped when
            /// that dispatch closes unpaid (<see cref="DropUnpairedDispatchDebrisRequests"/>).</summary>
            public uint DispatchPersistentId;
        }

        private static readonly HashSet<string> consumedRecoveryEventKeys = new HashSet<string>();
        private static readonly List<PendingRecoveryFundsRequest> pendingRecoveryFunds =
            new List<PendingRecoveryFundsRequest>();

        internal static int PendingRecoveryFundsCountForTesting => pendingRecoveryFunds.Count;

        internal static void ResetForTesting()
        {
            consumedRecoveryEventKeys.Clear();
            pendingRecoveryFunds.Clear();
        }

        /// <summary>
        /// Production reset for a cold load: drops the unpaired recovery requests and the
        /// consumed event keys of the previous game state, without the stale-flush Warn.
        /// </summary>
        internal static void ResetForSaveLoad()
        {
            int pending = pendingRecoveryFunds.Count;
            int consumed = consumedRecoveryEventKeys.Count;
            consumedRecoveryEventKeys.Clear();
            pendingRecoveryFunds.Clear();
            if (pending > 0 || consumed > 0)
                ParsekLog.Verbose(Tag,
                    $"ResetForSaveLoad: dropped pendingRecoveryFunds={pending} consumedKeys={consumed}");
        }

        internal static void ClearConsumedRecoveryEventKeys()
        {
            consumedRecoveryEventKeys.Clear();
        }

        internal static string BuildRecoveryEventDedupKey(GameStateEvent e)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2:R}|{3:R}|{4:R}|{5}",
                e.eventType,
                e.key ?? "",
                e.ut,
                e.valueBefore,
                e.valueAfter,
                e.recordingId ?? "");
        }

        internal static bool TryFindRecoveryFundsEvent(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            bool skipConsumed,
            out GameStateEvent matched,
            out string dedupKey)
        {
            return TryFindRecoveryFundsEvent(
                events,
                ut,
                skipConsumed,
                default(RecoveredVesselIdentity),
                out matched,
                out dedupKey);
        }

        internal static bool TryFindRecoveryFundsEvent(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            bool skipConsumed,
            RecoveredVesselIdentity preferredIdentity,
            out GameStateEvent matched,
            out string dedupKey,
            Func<string, bool> skipKey = null)
        {
            matched = default;
            dedupKey = null;
            if (events == null)
                return false;

            if (preferredIdentity.HasName &&
                TryFindRecoveryFundsEventCore(
                    events,
                    ut,
                    skipConsumed,
                    preferredIdentity,
                    matchMode: RecoveryEventIdentityMatchMode.RequireMatchingIdentity,
                    out matched,
                    out dedupKey,
                    skipKey))
            {
                return true;
            }

            if (preferredIdentity.HasName)
            {
                return TryFindRecoveryFundsEventCore(
                    events,
                    ut,
                    skipConsumed,
                    preferredIdentity,
                    matchMode: RecoveryEventIdentityMatchMode.RequireNoIdentity,
                    out matched,
                    out dedupKey,
                    skipKey);
            }

            return TryFindRecoveryFundsEventCore(
                events,
                ut,
                skipConsumed,
                preferredIdentity,
                matchMode: RecoveryEventIdentityMatchMode.Any,
                out matched,
                out dedupKey,
                skipKey);
        }

        private enum RecoveryEventIdentityMatchMode
        {
            Any,
            RequireMatchingIdentity,
            RequireNoIdentity
        }

        /// <summary>
        /// Stock's payout is never a loss. A mod may charge funds under the recovery reason
        /// (ScrapYard, per recovered part), before or after Parsek asks for the payout; such
        /// a charge pairs with no request and leaves it waiting for the payout.
        /// </summary>
        private static bool IsGain(GameStateEvent e)
        {
            return e.valueAfter > e.valueBefore;
        }

        /// <summary>
        /// True when a recovery-reason change that is not a gain lies in the pairing window
        /// for this vessel (named for it, or named for none).
        /// </summary>
        internal static bool HasRecoveryChargeNear(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            RecoveredVesselIdentity identity)
        {
            if (events == null)
                return false;

            for (int i = events.Count - 1; i >= 0; i--)
            {
                GameStateEvent e = events[i];
                if (e.eventType == GameStateEventType.FundsChanged
                    && e.key == LedgerOrchestrator.VesselRecoveryReasonKey
                    && Math.Abs(e.ut - ut) <= LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds
                    && !RecoveryPayoutContextStore.IsNotPayoutFundsEventDetail(e.detail)
                    && !IsGain(e)
                    && (!identity.HasName
                        || RecoveryEventSatisfiesIdentityMode(
                            e, identity, RecoveryEventIdentityMatchMode.RequireMatchingIdentity)
                        || RecoveryEventSatisfiesIdentityMode(
                            e, identity, RecoveryEventIdentityMatchMode.RequireNoIdentity)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryFindRecoveryFundsEventCore(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            bool skipConsumed,
            RecoveredVesselIdentity preferredIdentity,
            RecoveryEventIdentityMatchMode matchMode,
            out GameStateEvent matched,
            out string dedupKey,
            Func<string, bool> skipKey)
        {
            matched = default;
            dedupKey = null;

            for (int i = events.Count - 1; i >= 0; i--)
            {
                var e = events[i];
                if (e.eventType != GameStateEventType.FundsChanged) continue;
                if (e.key != LedgerOrchestrator.VesselRecoveryReasonKey) continue;
                if (Math.Abs(e.ut - ut) > LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds) continue;
                if (RecoveryPayoutContextStore.IsNotPayoutFundsEventDetail(e.detail)) continue;
                if (!IsGain(e)) continue;

                string candidateKey = BuildRecoveryEventDedupKey(e);
                if (skipConsumed && consumedRecoveryEventKeys.Contains(candidateKey)) continue;
                if (!RecoveryEventSatisfiesIdentityMode(e, preferredIdentity, matchMode)) continue;
                if (skipKey != null && skipKey(candidateKey)) continue;

                matched = e;
                dedupKey = candidateKey;
                return true;
            }

            return false;
        }

        internal static void OnRecoveryFundsEventRecorded(
            GameStateEvent evt,
            Func<double, RecoveredVesselIdentity, bool, bool> tryAddRecoveryFundsAction)
        {
            if (pendingRecoveryFunds.Count == 0)
                return;
            if (RecoveryPayoutContextStore.IsNotPayoutFundsEventDetail(evt.detail))
            {
                ParsekLog.Verbose(Tag,
                    $"OnRecoveryFundsEventRecorded: event at ut={evt.ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                    "is a strategy effect, not a recovery payout - no pending request pairs it");
                return;
            }
            if (!IsGain(evt))
            {
                ParsekLog.Verbose(Tag,
                    $"OnRecoveryFundsEventRecorded: event at ut={evt.ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"delta={(evt.valueAfter - evt.valueBefore).ToString("F1", CultureInfo.InvariantCulture)} " +
                    "is a charge, not a recovery payout - no pending request pairs it");
                return;
            }

            RecoveredVesselIdentity eventIdentity =
                RecoveryPayoutContextStore.ExtractIdentityFromFundsEventDetail(evt.detail);

            int bestIndex = FindBestPairingIndex(evt.ut, eventIdentity);
            if (bestIndex < 0)
                return;

            var request = pendingRecoveryFunds[bestIndex];
            if (tryAddRecoveryFundsAction(
                    request.Ut,
                    request.Identity,
                    request.Quick))
            {
                pendingRecoveryFunds.RemoveAt(bestIndex);
            }
        }

        internal static int FindBestPairingIndex(
            double eventUt,
            RecoveredVesselIdentity eventIdentity)
        {
            if (pendingRecoveryFunds.Count == 0)
                return -1;

            bool haveName = eventIdentity.HasName;

            int nameMatchBestIndex = -1;
            double nameMatchBestDistance = double.MaxValue;
            int nameMatchTies = 0;
            if (haveName)
            {
                for (int i = 0; i < pendingRecoveryFunds.Count; i++)
                {
                    if (!pendingRecoveryFunds[i].Identity.Matches(eventIdentity))
                        continue;

                    double distance = Math.Abs(pendingRecoveryFunds[i].Ut - eventUt);
                    if (distance > LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds) continue;

                    if (distance < nameMatchBestDistance)
                    {
                        nameMatchBestIndex = i;
                        nameMatchBestDistance = distance;
                        nameMatchTies = 1;
                    }
                    else if (distance == nameMatchBestDistance)
                    {
                        nameMatchTies++;
                    }
                }
            }

            if (nameMatchBestIndex >= 0)
            {
                if (nameMatchTies > 1)
                {
                    WarnPairingCandidateTie(eventUt, eventIdentity, byNameMatch: true,
                        bestDistance: nameMatchBestDistance);
                }
                return nameMatchBestIndex;
            }

            if (haveName)
                return -1;

            int fallbackBestIndex = -1;
            double fallbackBestDistance = double.MaxValue;
            int fallbackTies = 0;
            for (int i = 0; i < pendingRecoveryFunds.Count; i++)
            {
                double distance = Math.Abs(pendingRecoveryFunds[i].Ut - eventUt);
                if (distance > LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds) continue;

                if (distance < fallbackBestDistance)
                {
                    fallbackBestIndex = i;
                    fallbackBestDistance = distance;
                    fallbackTies = 1;
                }
                else if (distance == fallbackBestDistance)
                {
                    fallbackTies++;
                }
            }

            if (fallbackBestIndex >= 0 && fallbackTies > 1)
            {
                WarnPairingCandidateTie(eventUt, eventIdentity, byNameMatch: false,
                    bestDistance: fallbackBestDistance);
            }

            return fallbackBestIndex;
        }

        private static void WarnPairingCandidateTie(
            double eventUt, RecoveredVesselIdentity eventIdentity, bool byNameMatch, double bestDistance)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < pendingRecoveryFunds.Count; i++)
            {
                double distance = Math.Abs(pendingRecoveryFunds[i].Ut - eventUt);
                if (distance > LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds) continue;
                if (byNameMatch && !pendingRecoveryFunds[i].Identity.Matches(eventIdentity))
                    continue;
                if (distance != bestDistance) continue;

                if (sb.Length > 0) sb.Append(", ");
                AppendPendingRequestSummary(sb, pendingRecoveryFunds[i]);
            }

            string tier = byNameMatch ? "name-match" : "nearest-UT";
            ParsekLog.Warn(Tag,
                $"OnRecoveryFundsEventRecorded: multiple pending requests tied at " +
                $"{tier} distance={bestDistance.ToString("F3", CultureInfo.InvariantCulture)} " +
                $"for event ut={eventUt.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"vesselName='{eventIdentity.DisplayName}'. Candidates: [{sb}]. " +
                $"Picking first match in list order.");
        }

        internal static void FlushStalePendingRecoveryFunds(string reason)
        {
            if (pendingRecoveryFunds.Count == 0)
                return;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < pendingRecoveryFunds.Count; i++)
            {
                if (sb.Length > 0) sb.Append(", ");
                AppendPendingRequestSummary(sb, pendingRecoveryFunds[i]);
            }

            ParsekLog.Warn(Tag,
                $"FlushStalePendingRecoveryFunds ({reason ?? ""}): " +
                $"evicting {pendingRecoveryFunds.Count} unclaimed recovery request(s) " +
                $"that never received a paired FundsChanged(VesselRecovery) event. " +
                $"Entries: [{sb}]");

            pendingRecoveryFunds.Clear();
        }

        private static bool RecoveryEventSatisfiesIdentityMode(
            GameStateEvent e,
            RecoveredVesselIdentity preferredIdentity,
            RecoveryEventIdentityMatchMode matchMode)
        {
            if (matchMode == RecoveryEventIdentityMatchMode.Any)
                return true;

            RecoveredVesselIdentity eventIdentity =
                RecoveryPayoutContextStore.ExtractIdentityFromFundsEventDetail(e.detail);
            if (matchMode == RecoveryEventIdentityMatchMode.RequireNoIdentity)
                return !eventIdentity.HasName;

            return preferredIdentity.HasName &&
                   eventIdentity.HasName &&
                   preferredIdentity.Matches(eventIdentity);
        }

        private static void AppendPendingRequestSummary(
            System.Text.StringBuilder sb,
            PendingRecoveryFundsRequest request)
        {
            sb.Append(request.Identity.FormatForLog())
              .Append(" ut=").Append(request.Ut.ToString("F1", CultureInfo.InvariantCulture))
              .Append(" vesselType=").Append(request.VesselType)
              .Append(" ")
              .Append(RecoveryPayoutContextStore.DescribeExpectedFunds(request.PayoutContext));
        }

        private static bool ShouldSkipRecoveryFundsBeforePairing(
            RecoveryPayoutContext payoutContext,
            out string reason)
        {
            if (GameStateRecorder.SuppressResourceEvents)
            {
                reason = "resource events suppressed";
                return true;
            }

            if (GameStateRecorder.IsReplayingActions)
            {
                reason = "ledger replay in progress";
                return true;
            }

            if (payoutContext != null && payoutContext.HasFundsEarned)
            {
                // Only a zero payout is skipped: the recorder keeps stock's positive recovery
                // payout of any size (GameStateRecorder.IsFundsDeltaBelowThreshold, inside
                // RecoveryPayoutScope), so a payout under the recorder's funds threshold still
                // has an event to pair with.
                if (payoutContext.FundsEarned <= 0.0)
                {
                    reason = "stock expected zero recovery funds";
                    return true;
                }

                reason = null;
                return false;
            }

            reason = null;
            return false;
        }

        /// <summary>
        /// Pure: whether a debris recovery with no pair yet is left unbooked. A debris callback
        /// with no recovery-processing payout context is skipped, EXCEPT inside stock's
        /// recovery dispatch for that same vessel (<see cref="RecoveryDispatchScope"/>):
        /// stock's own <c>VesselRecovery</c> listener on the same <c>onVesselRecovered</c>
        /// event runs after Parsek's and pays it there (KSP 1.12.5, decompiled: the Space
        /// Center's debris clean-up, <c>ProtoVessel.Clean</c> on a vessel <c>FlightState</c>
        /// marked "debris cluttering up KSC", fires the event with quick=true and Funding pays
        /// in <c>onVesselRecoveryProcessing</c> inside the same call).
        /// </summary>
        internal static bool ShouldSkipDeferredRecoveryFunds(
            VesselType vesselType,
            RecoveryPayoutContext payoutContext,
            bool insideDispatchForVessel,
            out string reason)
        {
            if (vesselType == VesselType.Debris && payoutContext == null && !insideDispatchForVessel)
            {
                reason = "debris recovery without recovery-processing payout context";
                return true;
            }

            reason = null;
            return false;
        }

        /// <summary>Pure: a debris request deferred only because it is inside the dispatch.</summary>
        internal static bool IsDebrisDeferredInsideDispatch(
            VesselType vesselType, RecoveryPayoutContext payoutContext, bool insideDispatchForVessel)
        {
            return vesselType == VesselType.Debris && payoutContext == null && insideDispatchForVessel;
        }

        /// <summary>
        /// Drops the debris requests deferred inside the dispatch for <paramref name="persistentId"/>
        /// that the dispatch closed without paying (stock paid nothing for the debris), so no
        /// stale request waits for a payout that will never come. Returns the count dropped.
        /// </summary>
        internal static int DropUnpairedDispatchDebrisRequests(uint persistentId)
        {
            if (persistentId == 0 || pendingRecoveryFunds.Count == 0)
                return 0;
            int dropped = 0;
            for (int i = pendingRecoveryFunds.Count - 1; i >= 0; i--)
            {
                if (pendingRecoveryFunds[i].DispatchPersistentId != persistentId)
                    continue;
                ParsekLog.Verbose(Tag,
                    $"Recovery dispatch closed with no payout for deferred debris request " +
                    $"{pendingRecoveryFunds[i].Identity.FormatForLog()} " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} - dropped (stock paid nothing)");
                pendingRecoveryFunds.RemoveAt(i);
                dropped++;
            }
            return dropped;
        }

        internal static void RepairMissingRecoveryDedupKeys(
            IReadOnlyList<GameAction> actions,
            IReadOnlyList<GameStateEvent> events)
        {
            if (actions == null || actions.Count == 0 || events == null || events.Count == 0)
                return;

            var reservedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action.Type != GameActionType.FundsEarning) continue;
                if (action.FundsSource != FundsEarningSource.Recovery) continue;
                if (string.IsNullOrEmpty(action.DedupKey)) continue;
                reservedKeys.Add(action.DedupKey);
            }

            int scanned = 0;
            int repaired = 0;
            int unmatched = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action.Type != GameActionType.FundsEarning) continue;
                if (action.FundsSource != FundsEarningSource.Recovery) continue;
                if (!string.IsNullOrEmpty(action.DedupKey)) continue;

                scanned++;
                if (TryFindLegacyRecoveryDedupKey(action, events, reservedKeys, out string repairedKey))
                {
                    action.DedupKey = repairedKey;
                    reservedKeys.Add(repairedKey);
                    repaired++;
                }
                else
                {
                    unmatched++;
                }
            }

            if (scanned > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"RepairMissingRecoveryDedupKeys: scanned={scanned}, repaired={repaired}, unmatched={unmatched}");
            }
        }

        private static bool TryFindLegacyRecoveryDedupKey(
            GameAction action,
            IReadOnlyList<GameStateEvent> events,
            HashSet<string> reservedKeys,
            out string dedupKey)
        {
            dedupKey = null;
            if (action == null || events == null)
                return false;

            double bestUtDistance = double.MaxValue;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                var e = events[i];
                if (e.eventType != GameStateEventType.FundsChanged) continue;
                if (e.key != LedgerOrchestrator.VesselRecoveryReasonKey) continue;
                if (RecoveryPayoutContextStore.IsNotPayoutFundsEventDetail(e.detail)) continue;

                double utDistance = Math.Abs(e.ut - action.UT);
                if (utDistance > LedgerOrchestrator.VesselRecoveryEventEpsilonSeconds) continue;

                double delta = e.valueAfter - e.valueBefore;
                double amountTolerance = Math.Max(
                    LegacyRecoveryActionAmountTolerance,
                    Math.Abs(delta - (double)(float)delta));
                if (Math.Abs(delta - action.FundsAwarded) > amountTolerance) continue;

                string candidateKey = BuildRecoveryEventDedupKey(e);
                if (reservedKeys.Contains(candidateKey)) continue;
                if (utDistance >= bestUtDistance) continue;

                dedupKey = candidateKey;
                bestUtDistance = utDistance;
                if (utDistance == 0)
                    break;
            }

            return dedupKey != null;
        }

        /// <param name="dispatchPersistentId">The recovered vessel's persistentId when the
        /// callback fires inside stock's recovery dispatch for that same vessel (an open
        /// <see cref="RecoveryDispatchScope"/> naming it), else 0.</param>
        internal static void OnVesselRecoveryFunds(
            double ut,
            RecoveredVesselIdentity identity,
            bool quick,
            VesselType vesselType,
            RecoveryPayoutContext payoutContext,
            bool fundsPoolTracked,
            Func<double, RecoveredVesselIdentity, bool, bool> tryAddRecoveryFundsAction,
            uint dispatchPersistentId = 0)
        {
            if (!identity.HasName)
            {
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: empty vesselName at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} — skipping");
                return;
            }

            if (ShouldSkipRecoveryFundsBeforePairing(payoutContext, out string skipReason))
            {
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: {identity.FormatForLog()} (VesselType.{vesselType}) " +
                    $"at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} — " +
                    $"skipping deferred recovery-funds pairing ({skipReason})");
                return;
            }

            // Stock pays this debris later in the same dispatch, so a payout already recorded at
            // this moment is another vessel's (dropped debris of the same name): never pair it here.
            bool deferredInDispatch = IsDebrisDeferredInsideDispatch(
                vesselType, payoutContext, dispatchPersistentId != 0);
            if (!deferredInDispatch && tryAddRecoveryFundsAction(ut, identity, quick))
                return;

            if (ShouldSkipDeferredRecoveryFunds(
                    vesselType, payoutContext, dispatchPersistentId != 0, out skipReason))
            {
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: {identity.FormatForLog()} (VesselType.{vesselType}) " +
                    $"at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} — " +
                    $"skipping deferred recovery-funds pairing ({skipReason})");
                return;
            }

            if (!fundsPoolTracked)
            {
                // Science and Sandbox careers have no Funding: stock pays no recovery funds,
                // so no FundsChanged(VesselRecovery) can ever arrive to pair with and a
                // queued request would only be evicted with a Warn at the next scene switch.
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: {identity.FormatForLog()} (VesselType.{vesselType}) " +
                    $"at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} - " +
                    "skipping deferred recovery-funds pairing (career has no funds pool)");
                return;
            }

            AddPendingRecoveryFundsRequest(ut, identity, quick, vesselType, payoutContext,
                deferredInDispatch ? dispatchPersistentId : 0u);
            if (deferredInDispatch)
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: {identity.FormatForLog()} (VesselType.{vesselType}) " +
                    $"pid={dispatchPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                    $"at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} - debris recovery " +
                    "inside stock's recovery dispatch for this vessel: deferring, stock's " +
                    "VesselRecovery listener pays it later in the same dispatch");
            ParsekLog.Verbose(Tag,
                $"OnVesselRecoveryFunds: deferred pairing for {identity.FormatForLog()} " +
                $"at ut={ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"{RecoveryPayoutContextStore.DescribeExpectedFunds(payoutContext)} " +
                $"suppressResourceEvents={GameStateRecorder.SuppressResourceEvents} " +
                $"isReplayingActions={GameStateRecorder.IsReplayingActions} " +
                $"until FundsChanged(VesselRecovery) is recorded");
        }

        private static void AddPendingRecoveryFundsRequest(
            double ut,
            RecoveredVesselIdentity identity,
            bool quick,
            VesselType vesselType,
            RecoveryPayoutContext payoutContext,
            uint dispatchPersistentId = 0)
        {
            pendingRecoveryFunds.Add(new PendingRecoveryFundsRequest
            {
                DispatchPersistentId = dispatchPersistentId,
                Ut = ut,
                Identity = identity,
                Quick = quick,
                VesselType = vesselType,
                PayoutContext = payoutContext
            });

            if (pendingRecoveryFunds.Count > LedgerOrchestrator.PendingRecoveryFundsStaleThreshold)
            {
                ParsekLog.Warn(Tag,
                    $"OnVesselRecoveryFunds: pending queue exceeded threshold " +
                    $"(count={pendingRecoveryFunds.Count} > {LedgerOrchestrator.PendingRecoveryFundsStaleThreshold}) " +
                    $"— paired FundsChanged(VesselRecovery) events may be missing. " +
                    $"Latest deferred request {identity.FormatForLog()} " +
                    $"ut={ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"vesselType={vesselType} {RecoveryPayoutContextStore.DescribeExpectedFunds(payoutContext)}");
            }
        }

        internal static bool TryAddVesselRecoveryFundsAction(
            double ut,
            RecoveredVesselIdentity identity,
            bool quick,
            Func<RecoveredVesselIdentity, double, string> pickRecoveryRecordingId,
            Func<int> allocateKscSequence,
            IReadOnlyList<GameAction> actions,
            Action<double> recalculateAndPatch)
        {
            if (!TryFindRecoveryFundsEvent(
                    GameStateStore.Events,
                    ut,
                    skipConsumed: true,
                    preferredIdentity: identity,
                    out GameStateEvent matched,
                    out string dedupKey))
            {
                return false;
            }

            double delta = matched.valueAfter - matched.valueBefore;
            if (HasRecoveryActionForDedupKey(actions, dedupKey))
            {
                consumedRecoveryEventKeys.Add(dedupKey);
                ParsekLog.Verbose(Tag,
                    $"OnVesselRecoveryFunds: paired event for '{identity.DisplayName}' at ut={matched.ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"already exists in ledger (dedupKey='{dedupKey}') — skipping duplicate add");
                return true;
            }

            string recordingId = pickRecoveryRecordingId(identity, matched.ut);

            consumedRecoveryEventKeys.Add(dedupKey);

            int sequence = allocateKscSequence();

            var action = new GameAction
            {
                UT = matched.ut,
                Type = GameActionType.FundsEarning,
                RecordingId = recordingId,
                FundsAwarded = (float)delta,
                FundsSource = FundsEarningSource.Recovery,
                DedupKey = dedupKey,
                // A payout a recording owns goes by its recording: the recording's next commit
                // builds the same row without this id, and the two must share one key.
                RecoveredPartId = string.IsNullOrEmpty(recordingId)
                    ? RecoveryPayoutContextStore.UncoveredPartOf(matched.detail) : 0u,
                Sequence = sequence
            };

            Ledger.AddAction(action, LedgerRowWriter.StockApplied);

            ParsekLog.Info(Tag,
                $"VesselRecovery funds patched: vessel='{identity.DisplayName}' " +
                $"amount={delta.ToString("F0", CultureInfo.InvariantCulture)} " +
                $"ut={matched.ut.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"recordingId={recordingId ?? "(none)"} quick={quick}");

            recalculateAndPatch(matched.ut);
            return true;
        }

        /// <summary>True when a Recovery row under another tag than <paramref name="recordingId"/>
        /// (another recording, or none) already books this payout: a commit must not book it
        /// again.</summary>
        internal static bool IsBookedByAnotherRow(
            IReadOnlyList<GameAction> actions, string dedupKey, string recordingId)
        {
            if (actions == null || string.IsNullOrEmpty(dedupKey))
                return false;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction action = actions[i];
                if (action != null
                    && action.Type == GameActionType.FundsEarning
                    && action.FundsSource == FundsEarningSource.Recovery
                    && string.Equals(action.DedupKey, dedupKey, StringComparison.Ordinal)
                    && !string.Equals(action.RecordingId ?? "", recordingId ?? "", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        internal static bool HasRecoveryActionForDedupKey(IReadOnlyList<GameAction> actions, string dedupKey)
        {
            if (string.IsNullOrEmpty(dedupKey))
                return false;
            if (actions == null)
                return false;

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action.Type != GameActionType.FundsEarning) continue;
                if (action.FundsSource != FundsEarningSource.Recovery) continue;
                if (!string.Equals(action.DedupKey, dedupKey, StringComparison.Ordinal)) continue;
                return true;
            }

            return false;
        }
    }
}
