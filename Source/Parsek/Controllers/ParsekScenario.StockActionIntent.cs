using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // Stock-action intent and switch-segment session markers the scenario owns: arm, clear and the
    // load-time freshness check.
    public partial class ParsekScenario
    {
        /// <summary>
        /// Pending stock-action intent armed by a Tracking Station Fly / KSC
        /// marker Fly / Map Switch-To click and not yet consumed by the
        /// FLIGHT-side scene-load tail. Null when no UI click is in flight.
        /// </summary>
        internal StockActionIntentMarker CurrentStockActionIntent => activeStockActionIntent;

        /// <summary>
        /// Active switch-segment session (live attempt or pending-after-reload).
        /// Null outside an active switch-segment attempt.
        /// </summary>
        internal SwitchSegmentSession ActiveSwitchSegmentSession => activeSwitchSegmentSession;

        /// <summary>
        /// Arms a new stock-action intent marker. Replaces any previously
        /// armed marker (which is then logged as superseded). Idempotent
        /// on a structurally identical marker; callers must rebuild the
        /// marker rather than mutate an armed one in place.
        /// </summary>
        internal void ArmStockActionIntent(StockActionIntentMarker marker)
        {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            if (activeStockActionIntent != null)
            {
                ParsekLog.Info("SwitchIntent",
                    $"intent superseded: prior intentId={activeStockActionIntent.IntentId:D} " +
                    $"action={activeStockActionIntent.Action} reason=stale-intent-superseded " +
                    $"new intentId={marker.IntentId:D} action={marker.Action}");
            }
            activeStockActionIntent = marker;
            StockActionIntentLoadTie.NoteArmed(marker);
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("SwitchIntent",
                $"armed: intentId={marker.IntentId:D} action={marker.Action} " +
                $"targetPid={marker.TargetVesselPersistentId.ToString(ic)} " +
                $"sourceScene={marker.SourceScene} " +
                $"capturedUT={marker.CapturedUT.ToString("R", ic)} " +
                $"capturedRealtime={marker.CapturedRealtime.ToString("R", ic)}");
        }

        /// <summary>
        /// Clears the current stock-action intent marker with a reason.
        /// Idempotent: clearing with no marker armed logs a Verbose line
        /// and returns.
        /// </summary>
        internal void ClearStockActionIntent(string reason)
        {
            if (activeStockActionIntent == null)
            {
                ParsekLog.Verbose("SwitchIntent",
                    $"clear no-op: no marker armed (reason={reason ?? "<none>"})");
                return;
            }
            var marker = activeStockActionIntent;
            activeStockActionIntent = null;
            StockActionIntentLoadTie.NoteCleared(marker);
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("SwitchIntent",
                $"cleared: intentId={marker.IntentId:D} action={marker.Action} " +
                $"targetPid={marker.TargetVesselPersistentId.ToString(ic)} " +
                $"reason={reason ?? "<none>"} ageS={IntentAgeText(marker)}");
        }

        /// <summary>
        /// Seconds of real time since the click that armed <paramref name="marker"/>, for the
        /// intent log lines: for a Fly it is mostly the scene load, which has no limit (todo
        /// FLY-INTENT-EXPIRES-ON-SLOW-LOAD). "unknown" outside KSP.
        /// </summary>
        private static string IntentAgeText(StockActionIntentMarker marker)
        {
            float now;
            try
            {
                now = StockActionIntentLoadTie.CurrentRealtime();
            }
            catch (Exception)
            {
                return "unknown";
            }
            return FormatIntentAge(now, marker.CapturedRealtime);
        }

        internal static string FormatIntentAge(float now, float captured)
        {
            return ((double)now - captured).ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Arms an active switch-segment session. Replaces any previously
        /// armed session (which is logged as superseded).
        /// </summary>
        internal void ArmSwitchSegmentSession(SwitchSegmentSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (activeSwitchSegmentSession != null)
            {
                ParsekLog.Info("SwitchSegment",
                    $"session superseded: prior sessionId={activeSwitchSegmentSession.SessionId:D} " +
                    $"reason=session-superseded new sessionId={session.SessionId:D}");
            }
            activeSwitchSegmentSession = session;
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("SwitchSegment",
                $"armed: sessionId={session.SessionId:D} intentId={session.IntentId:D} " +
                $"entryReason={session.EntryReason} " +
                $"treeId={session.TreeId ?? "<null>"} " +
                $"parentRecordingId={session.ParentRecordingId ?? "<null>"} " +
                $"activeSegmentRecordingId={session.ActiveSegmentRecordingId ?? "<null>"} " +
                $"sourcePid={session.SourceVesselPersistentId.ToString(ic)} " +
                $"focusedPid={session.FocusedVesselPersistentId.ToString(ic)} " +
                $"switchUT={session.SwitchUT.ToString("R", ic)} " +
                $"endingStampedRecordingId={session.EndingStampedRecordingId ?? "<null>"}");
        }

        /// <summary>
        /// Clears the active switch-segment session with a reason.
        /// Idempotent: clearing with no session armed logs Verbose only.
        /// </summary>
        internal void ClearSwitchSegmentSession(string reason)
        {
            if (activeSwitchSegmentSession == null)
            {
                ParsekLog.Verbose("SwitchSegment",
                    $"clear no-op: no session armed (reason={reason ?? "<none>"})");
                return;
            }
            var session = activeSwitchSegmentSession;
            activeSwitchSegmentSession = null;
            ParsekLog.Info("SwitchSegment",
                $"cleared: sessionId={session.SessionId:D} intentId={session.IntentId:D} " +
                $"entryReason={session.EntryReason} reason={reason ?? "<none>"}");
        }

        /// <summary>
        /// Drops a switch-segment session the load installed from a save that no longer
        /// describes the live game (todo REWIND-RESURRECTS-CLEARED-SWITCH-SESSION): a plain
        /// rewind's (the segment lies in the future the rewind leaves, and the rewind's scene
        /// exit already cleared the in-memory one), or one whose segment recording is committed
        /// and held by no live tree (the scene exit committed it after the save was written).
        /// Runs once the load has restored its trees: at the end of the plain-rewind branch and
        /// in the shared tail after the load-time sweep. Returns the drop reason, or null.
        /// </summary>
        internal string DropStaleLoadedSwitchSegmentSession(bool plainRewind, string site)
        {
            SwitchSegmentSession session = activeSwitchSegmentSession;
            if (session == null)
                return null;
            string reason = SwitchSegmentAttempts.ClassifyStaleLoadedSession(
                session,
                plainRewind,
                RecordingStore.IsCommittedRecordingId,
                SwitchSegmentAttempts.IsRecordingHeldByLiveTree);
            if (reason == null)
            {
                ParsekLog.Verbose("SwitchSegment",
                    $"loaded session kept: sessionId={session.SessionId:D} " +
                    $"segment={session.ActiveSegmentRecordingId ?? "<null>"} site={site ?? "<none>"}");
                return null;
            }
            ClearSwitchSegmentSession(
                $"stale-loaded-session: {reason} segment={session.ActiveSegmentRecordingId ?? "<null>"} " +
                $"tree={session.TreeId ?? "<null>"} site={site ?? "<none>"}");
            return reason;
        }

        /// <summary>
        /// Called by <see cref="LoadRewindStagingState"/> right after the intent
        /// marker is loaded. Applies the cross-run / own-load / TTL / UT
        /// regression staleness checks and clears the marker with the
        /// appropriate reason on a miss. A fresh marker stays armed for the
        /// consume site.
        /// </summary>
        private void ValidateLoadedStockActionIntentFreshness()
        {
            if (activeStockActionIntent == null)
                return;
            float currentRealtime = StockActionIntentLoadTie.CurrentRealtime();
            double currentUT = Planetarium.fetch != null
                ? Planetarium.GetUniversalTime()
                : activeStockActionIntent.CapturedUT;
            var classification = StockActionIntentMarker.EvaluateStaleness(
                activeStockActionIntent,
                ParsekProcess.ProcessSessionId,
                currentRealtime,
                currentUT,
                StockActionIntentLoadTie.Current);
            switch (classification)
            {
                case StockActionIntentStaleness.StaleCrossRun:
                    ClearStockActionIntent("stale-cross-run");
                    return;
                case StockActionIntentStaleness.StaleIntentNotItsLoad:
                    ClearStockActionIntent("stale-intent-not-its-load");
                    return;
                case StockActionIntentStaleness.StaleIntentTtlExpired:
                case StockActionIntentStaleness.StaleIntentUtRegressed:
                    ClearStockActionIntent("stale-intent");
                    return;
                case StockActionIntentStaleness.Fresh:
                default:
                    ParsekLog.Info("SwitchIntent",
                        $"intent kept-armed on OnLoad: intentId={activeStockActionIntent.IntentId:D} " +
                        $"action={activeStockActionIntent.Action} " +
                        $"targetPid={activeStockActionIntent.TargetVesselPersistentId} " +
                        $"ageS={IntentAgeText(activeStockActionIntent)} " +
                        $"loadStage={StockActionIntentLoadTie.Current.Stage}");
                    return;
            }
        }
    }
}
