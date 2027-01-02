using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The unpaid world-record reach (todo REPLAY-RECORD-UNPAID-REACH-LOST, owner ruling
    /// 2026-12-01): a stock record node (<c>RecordsAltitude</c> / <c>Depth</c> / <c>Speed</c> /
    /// <c>Distance</c>) that improves its record while it stands below the first reward
    /// threshold pays nothing, so no <see cref="GameStateEventType.MilestoneAchieved"/> carries
    /// it and a rewind followed by a fast-forward forgot the record. This captures it as one
    /// zero-money <see cref="GameStateEventType.MilestoneRecordReached"/> event per (record,
    /// recording) scope, staged on the live recording like every flight event (a pre-recording
    /// one goes to the ledger at once), which the commit turns into a
    /// <see cref="GameActionType.MilestoneRecordReached"/> row the replay restores from.
    ///
    /// <para>Decompiled KSP 1.12.5 <c>RecordsDepth.iterateVessels</c> (the other three alike):
    /// on every improvement it sets <c>record</c>, then calls <c>Reach()</c>
    /// (<c>OnProgressReached</c>) when the record holder changes, else stamps
    /// <c>AchieveDate</c> and calls <c>Achieve()</c> (<c>OnProgressAchieved</c>); the award
    /// check runs after. So inside either event <c>rewardInterval</c> still names the next
    /// threshold to pay: 1 while nothing is paid. The frame that crosses the first threshold
    /// is the award's, not an unpaid reach.</para>
    ///
    /// <para>Bounded like the world-record award fold (crash fix 2026-06-26): a sustained
    /// climb improves the record every frame, so later improvements raise the seed event's
    /// value and move its UT to the improvement (the date stock gives the node) in place, and
    /// the seed's own ledger row when the direct path already wrote one. No new event, no new
    /// row and no recalculation per frame; the seed is found through a validated cached index.
    /// No reward, no stock call, no GameEvent.</para>
    /// </summary>
    internal partial class GameStateRecorder
    {
        internal const string RecordReachDetailKey = "record";

        // The record patch's own tolerance (KspStatePatcher.RecordStateEpsilon).
        private const double RecordReachEpsilon = 0.000001;

        internal enum RecordReachDecision
        {
            Capture,
            NotRecordNode,
            Replaying,
            Complete,
            ThresholdPaid,
            NoValue,
            NoThreshold,
            CrossingFrame
        }

        /// <summary>The live <c>record</c> value of a stock record node, NaN for any other node.</summary>
        internal static double ReadStockRecordValue(ProgressNode node)
        {
            if (node is KSPAchievements.RecordsAltitude altitude) return altitude.record;
            if (node is KSPAchievements.RecordsDepth depth) return depth.record;
            if (node is KSPAchievements.RecordsSpeed speed) return speed.record;
            if (node is KSPAchievements.RecordsDistance distance) return distance.record;
            return double.NaN;
        }

        /// <summary>
        /// The next reward threshold stock will pay for a record node: its private
        /// <c>rewardThreshold</c>, or, before stock first set it (a node that was never loaded
        /// with a record), the node's first threshold. NaN when neither is known.
        /// </summary>
        internal static double ReadStockNextRecordThreshold(ProgressNode node)
        {
            FieldInfo field = null;
            if (node is KSPAchievements.RecordsAltitude) field = RecordReachCaptureCache.AltitudeThresholdField;
            else if (node is KSPAchievements.RecordsDepth) field = RecordReachCaptureCache.DepthThresholdField;
            else if (node is KSPAchievements.RecordsSpeed) field = RecordReachCaptureCache.SpeedThresholdField;
            else if (node is KSPAchievements.RecordsDistance) field = RecordReachCaptureCache.DistanceThresholdField;
            if (field != null)
            {
                object value = field.GetValue(node);
                if (value is double d && d > 0.0 && !double.IsNaN(d) && !double.IsInfinity(d)
                    && d != double.MaxValue)
                    return d;
            }
            return KspStatePatcher.TryGetFirstRecordThreshold(node, out double first) ? first : double.NaN;
        }

        /// <summary>
        /// Pure: whether a record node's improvement is an unpaid first-band reach to capture.
        /// Only a record node, outside the action replay, not complete, with nothing paid
        /// (stock's <c>rewardInterval</c> still 1), a positive record and a record strictly
        /// below the next threshold (the frame that reaches it is the award's).
        /// </summary>
        internal static RecordReachDecision DecideRecordReach(bool isRecordNode, bool replaying,
            bool complete, int rewardInterval, double record, double nextThreshold)
        {
            if (!isRecordNode) return RecordReachDecision.NotRecordNode;
            if (replaying) return RecordReachDecision.Replaying;
            if (complete) return RecordReachDecision.Complete;
            if (rewardInterval != 1) return RecordReachDecision.ThresholdPaid;
            if (double.IsNaN(record) || double.IsInfinity(record) || record <= RecordReachEpsilon)
                return RecordReachDecision.NoValue;
            if (double.IsNaN(nextThreshold) || double.IsInfinity(nextThreshold) || nextThreshold <= 0.0)
                return RecordReachDecision.NoThreshold;
            if (!(record < nextThreshold - RecordReachEpsilon))
                return RecordReachDecision.CrossingFrame;
            return RecordReachDecision.Capture;
        }

        // OnProgressReached / OnProgressAchieved fire for every progress node; the handlers are
        // instance methods (a static method handed to EventData.Add throws).
        private void OnProgressReachedForRecord(ProgressNode node)
        {
            OnRecordProgress(node);
        }

        private void OnProgressAchievedForRecord(ProgressNode node)
        {
            OnRecordProgress(node);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnRecordProgress(ProgressNode node)
        {
            if (node == null || !KspStatePatcher.IsRepeatableRecordType(node))
                return;
            CaptureRecordReach(node, Planetarium.GetUniversalTime());
        }

        /// <summary>
        /// The node-level entry of the capture: decides (<see cref="DecideRecordReach"/>), refuses
        /// a camera drone's record (<see cref="FarWatchAwardScope"/>), then records it
        /// (<see cref="RegisterRecordReach"/>). Returns true when an event was written or raised.
        /// Internal static for testability (production passes the Planetarium UT).
        /// </summary>
        internal static bool CaptureRecordReach(ProgressNode node, double ut)
        {
            bool isRecord = KspStatePatcher.IsRepeatableRecordType(node);
            if (!isRecord)
                return false;
            if (IsReplayingActions)
            {
                ParsekLog.VerboseRateLimited("GameStateRecorder", "record-reach-replay",
                    "MilestoneRecordReached suppressed during action replay");
                return false;
            }
            int interval = node.IsComplete ? 0 : ReadRecordRewardInterval(node);
            double record = ReadStockRecordValue(node);
            double threshold = interval == 1 ? ReadStockNextRecordThreshold(node) : double.NaN;
            RecordReachDecision decision = DecideRecordReach(true, false, node.IsComplete,
                interval, record, threshold);
            if (decision == RecordReachDecision.ThresholdPaid || decision == RecordReachDecision.Complete)
            {
                // The steady state of every record past its first band, on every improvement
                // frame: constant strings, nothing built per frame.
                ParsekLog.VerboseRateLimited("GameStateRecorder",
                    decision == RecordReachDecision.Complete ? "record-reach-skip-complete" : "record-reach-skip-paid",
                    decision == RecordReachDecision.Complete
                        ? "MilestoneRecordReached skipped: the record node is complete"
                        : "MilestoneRecordReached skipped: the record node has paid a threshold (not an unpaid reach)");
                return false;
            }
            if (decision != RecordReachDecision.Capture)
            {
                ParsekLog.VerboseRateLimited("GameStateRecorder",
                    "record-reach-skip-" + (node.Id ?? "") + "-" + decision,
                    $"MilestoneRecordReached skipped for '{node.Id ?? ""}': {decision} " +
                    $"(interval={interval.ToString(CultureInfo.InvariantCulture)} " +
                    $"record={record.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"nextThreshold={threshold.ToString("R", CultureInfo.InvariantCulture)})");
                return false;
            }
            string milestoneId = QualifyMilestoneId(node);
            if (FarWatchAwardScope.ShouldRefuseAward(node, "MilestoneRecordReached", milestoneId))
                return false;
            return RegisterRecordReach(milestoneId, record, ut);
        }

        /// <summary>Pure: the <see cref="GameStateEventType.MilestoneRecordReached"/> event.</summary>
        internal static GameStateEvent BuildRecordReachEvent(double ut, string milestoneId, double record)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.MilestoneRecordReached,
                key = milestoneId ?? "",
                detail = RecordReachDetailKey + "=" + record.ToString("R", CultureInfo.InvariantCulture)
            };
        }

        /// <summary>Pure: the record value an event's detail carries, NaN when none.</summary>
        internal static double ParseRecordReachDetail(string detail)
        {
            if (string.IsNullOrEmpty(detail))
                return double.NaN;
            string prefix = RecordReachDetailKey + "=";
            string[] parts = detail.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                if (double.TryParse(parts[i].Substring(prefix.Length), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out double value))
                    return value;
            }
            return double.NaN;
        }

        /// <summary>
        /// Records an unpaid world-record reach of <paramref name="milestoneId"/> at
        /// <paramref name="record"/>: raises the (record, recording) scope's seed event (and the
        /// direct path's row) in place when one exists, else emits the seed, tagged to the live
        /// recording by <see cref="Emit(ref GameStateEvent, string)"/>, and forwards an ownerless
        /// one to the ledger at once. Under an armed committed-tree restore attempt an event of
        /// the scope at or before the attempt's cutoff is history, never the seed. Returns true
        /// when an event was emitted or raised. Internal static for testability.
        /// </summary>
        internal static bool RegisterRecordReach(string milestoneId, double record, double ut)
        {
            if (IsReplayingActions)
            {
                ParsekLog.VerboseRateLimited("GameStateRecorder", "record-reach-replay",
                    "MilestoneRecordReached suppressed during action replay");
                return false;
            }
            if (string.IsNullOrEmpty(milestoneId) || !MilestonesModule.IsRepeatableWorldRecordMilestone(milestoneId)
                || !MilestonesModule.IsUsableRecordReach(record, ut))
            {
                ParsekLog.Verbose("GameStateRecorder",
                    $"MilestoneRecordReached: '{milestoneId ?? ""}' record={record.ToString("R", CultureInfo.InvariantCulture)} " +
                    "is not a world record with a positive finite value - skipped");
                return false;
            }

            string scopeTag = ResolveCurrentRecordingTag() ?? "";
            string scopeKey = milestoneId + "|" + scopeTag;
            bool hasCutoff = CommittedTreeRestoreAttempt.TryGetEventCutoff(scopeTag, out double cutoffUT);
            if (TryFindRecordReachSeed(scopeKey, milestoneId, scopeTag, hasCutoff, cutoffUT,
                    out int seedIndex, out int seedRowIndex))
            {
                return RaiseRecordReachSeed(scopeKey, milestoneId, scopeTag, seedIndex, seedRowIndex,
                    record, ut, hasCutoff, cutoffUT);
            }

            // Under a restore attempt the commit reads only the scope's events after the cutoff,
            // and the seed search skips the rest: a seed at or before it would be history at
            // once, and every later improvement frame would emit another.
            if (hasCutoff && !(ut > cutoffUT))
            {
                ParsekLog.VerboseRateLimited("GameStateRecorder", "record-reach-before-cutoff-" + scopeKey,
                    $"MilestoneRecordReached '{milestoneId}' (scope='{scopeTag}') at ut={ut.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"is at or before the restore attempt's cutoff {cutoffUT.ToString("R", CultureInfo.InvariantCulture)} - not recorded");
                return false;
            }

            var evt = BuildRecordReachEvent(ut, milestoneId, record);
            Emit(ref evt, "MilestoneRecordReached");
            ParsekLog.Info("GameStateRecorder",
                $"Game state: MilestoneRecordReached '{milestoneId}' record={record.ToString("R", CultureInfo.InvariantCulture)} " +
                $"ut={ut.ToString("R", CultureInfo.InvariantCulture)} recordingId='{evt.recordingId ?? ""}' " +
                "(an unpaid world record: no reward; the replay restores it)");
            int rowIndex = -1;
            if (ShouldForwardDirectLedgerEvent(evt.recordingId, HasClaimingLiveRecorder()))
            {
                LedgerOrchestrator.OnKscSpending(evt);
                rowIndex = FindRecordReachRowIndex(milestoneId, evt.recordingId ?? "", evt.ut, hasCutoff, cutoffUT);
            }
            int index = FindRecordReachEventIndex(milestoneId, evt.recordingId ?? "", hasCutoff, cutoffUT, evt);
            if (index >= 0)
                CacheRecordReachSeed(scopeKey, index, rowIndex);
            return true;
        }

        private static void CacheRecordReachSeed(string scopeKey, int index, int rowIndex)
        {
            GameStateEvent e = GameStateStore.Events[index];
            RecordReachCaptureCache.Set(scopeKey, new RecordReachCaptureCache.ReachSeedSlot
            {
                EventIndex = index,
                EventUT = e.ut,
                CaptureSequence = e.captureSequence,
                RowIndex = rowIndex,
            });
        }

        private static bool RaiseRecordReachSeed(string scopeKey, string milestoneId, string scopeTag,
            int seedIndex, int seedRowIndex, double record, double ut, bool hasCutoff, double cutoffUT)
        {
            var ic = CultureInfo.InvariantCulture;
            GameStateEvent seedEvent = GameStateStore.Events[seedIndex];
            double prior = ParseRecordReachDetail(seedEvent.detail);
            if (!double.IsNaN(prior) && !(record > prior + RecordReachEpsilon))
            {
                ParsekLog.VerboseRateLimited("GameStateRecorder", "record-reach-not-above-" + scopeKey,
                    $"MilestoneRecordReached '{milestoneId}' (scope='{scopeTag}') record={record.ToString("R", ic)} " +
                    $"is not above the seed's {prior.ToString("R", ic)} - kept");
                return false;
            }
            GameStateEvent updated = seedEvent;
            double seedUT = seedEvent.ut;
            updated.detail = BuildRecordReachEvent(ut, milestoneId, record).detail;
            if (ut > updated.ut)
                updated.ut = ut;
            if (!GameStateStore.TryReplaceEventAt(seedIndex, seedEvent, updated))
            {
                RecordReachCaptureCache.Remove(scopeKey);
                ParsekLog.Warn("GameStateRecorder",
                    $"MilestoneRecordReached '{milestoneId}' (scope='{scopeTag}'): the seed moved before it " +
                    "could be raised - kept the stored value");
                return false;
            }

            // The direct path's own row (an untagged scope), matched by the seed's UT like the
            // award fold matches: a scope staged on a recording has no row before its commit.
            string seedTag = seedEvent.recordingId ?? "";
            int rowIndex = seedRowIndex;
            if (rowIndex >= 0 && !IsRecordReachRowAt(rowIndex, milestoneId, seedTag, seedUT, hasCutoff, cutoffUT))
                rowIndex = -1;
            if (rowIndex < 0 && string.IsNullOrEmpty(seedTag))
                rowIndex = FindRecordReachRowIndex(milestoneId, seedTag, seedUT, hasCutoff, cutoffUT);
            if (rowIndex >= 0)
            {
                GameAction row = Ledger.Actions[rowIndex];
                row.MilestoneRecordReach = record;
                if (!double.IsNaN(row.CapturedUT) && !double.IsInfinity(row.CapturedUT))
                {
                    // A row LedgerHeldWindow.StampKscOriginRow dated at the held-through UT keeps
                    // that dating: the capture moment moves, the ledger date never falls back.
                    row.CapturedUT = updated.ut;
                    row.UT = Math.Max(row.UT,
                        LedgerHeldWindow.ResolveKscRowUT(updated.ut, LedgerHeldWindow.HeldThroughUT));
                }
                else
                {
                    row.UT = updated.ut;
                }
            }
            CacheRecordReachSeed(scopeKey, seedIndex, rowIndex);
            ParsekLog.VerboseRateLimited("GameStateRecorder", "record-reach-raise-" + scopeKey,
                $"MilestoneRecordReached '{milestoneId}' (scope='{scopeTag}') raised in place: " +
                $"record {(double.IsNaN(prior) ? "?" : prior.ToString("R", ic))} -> {record.ToString("R", ic)} " +
                $"ut={updated.ut.ToString("R", ic)} ledgerRow={(rowIndex >= 0 ? "updated" : "none")} " +
                "(no new event, no new row, no recalc)");
            return true;
        }

        // The cached slot is the scope's seed only while the store still holds that reach event
        // at that index (type, record, UT and capture number); otherwise rescan.
        private static bool TryFindRecordReachSeed(string scopeKey, string milestoneId, string scopeTag,
            bool hasCutoff, double cutoffUT, out int index, out int rowIndex)
        {
            var events = GameStateStore.Events;
            RecordReachCaptureCache.ReachSeedSlot slot;
            if (RecordReachCaptureCache.TryGet(scopeKey, out slot)
                && slot.EventIndex >= 0 && slot.EventIndex < events.Count)
            {
                GameStateEvent e = events[slot.EventIndex];
                if (e.eventType == GameStateEventType.MilestoneRecordReached
                    && string.Equals(e.key, milestoneId, StringComparison.Ordinal)
                    && e.ut == slot.EventUT
                    && e.captureSequence == slot.CaptureSequence
                    && (!hasCutoff || (e.ut > cutoffUT && !CommittedTreeRestoreAttempt.IsStoredBeforeAttempt(e))))
                {
                    index = slot.EventIndex;
                    rowIndex = slot.RowIndex;
                    return true;
                }
            }
            RecordReachCaptureCache.Remove(scopeKey);
            rowIndex = -1;
            index = FindRecordReachEventIndex(milestoneId, scopeTag, hasCutoff, cutoffUT, null);
            if (index < 0)
                return false;
            CacheRecordReachSeed(scopeKey, index, -1);
            return true;
        }

        // The scope's latest reach event (an exact event when one is given), skipping history
        // at or before a restore attempt's cutoff; -1 when none.
        private static int FindRecordReachEventIndex(string milestoneId, string scopeTag,
            bool hasCutoff, double cutoffUT, GameStateEvent? exact)
        {
            var events = GameStateStore.Events;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                GameStateEvent e = events[i];
                if (e.eventType != GameStateEventType.MilestoneRecordReached) continue;
                if (exact.HasValue)
                {
                    if (GameStateStore.EventIdentityMatches(e, exact.Value))
                        return i;
                    continue;
                }
                if (!string.Equals(e.key, milestoneId, StringComparison.Ordinal)) continue;
                if (!string.Equals(e.recordingId ?? "", scopeTag, StringComparison.Ordinal)) continue;
                if (hasCutoff && (!(e.ut > cutoffUT) || CommittedTreeRestoreAttempt.IsStoredBeforeAttempt(e))) continue;
                return i;
            }
            return -1;
        }

        private static bool IsRecordReachRowAt(int index, string milestoneId, string scopeTag,
            double seedUT, bool hasCutoff, double cutoffUT)
        {
            if (!LedgerOrchestrator.IsInitialized)
                return false;
            var actions = Ledger.Actions;
            if (index < 0 || index >= actions.Count)
                return false;
            GameAction a = actions[index];
            return a != null
                && a.Type == GameActionType.MilestoneRecordReached
                && string.Equals(a.MilestoneId, milestoneId, StringComparison.Ordinal)
                && string.Equals(a.RecordingId ?? "", scopeTag, StringComparison.Ordinal)
                && (!hasCutoff || LedgerHeldWindow.CaptureMomentUT(a) > cutoffUT)
                && Math.Abs(LedgerHeldWindow.CaptureMomentUT(a) - seedUT) <= 0.1;
        }

        private static int FindRecordReachRowIndex(string milestoneId, string scopeTag, double seedUT,
            bool hasCutoff, double cutoffUT)
        {
            if (!LedgerOrchestrator.IsInitialized)
                return -1;
            for (int i = Ledger.Actions.Count - 1; i >= 0; i--)
            {
                if (IsRecordReachRowAt(i, milestoneId, scopeTag, seedUT, hasCutoff, cutoffUT))
                    return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// The unpaid world-record reach capture's caches (<see cref="GameStateRecorder.RegisterRecordReach"/>):
    /// stock's private next-threshold field per record node type, and a validated index of each
    /// (record, recording) scope's seed event. Every read of the index re-checks the slot against
    /// the store and rescans on a miss, so a stale entry costs one scan and no load can carry
    /// state through it. Primitives only: the cache depends on no other Parsek type.
    /// </summary>
    internal static class RecordReachCaptureCache
    {
        /// <summary>The seed of one (record, recording) scope: where its event sits in the
        /// game-state store, the UT and capture number it held when last written, and the index
        /// of the direct path's ledger row (-1: none).</summary>
        internal struct ReachSeedSlot
        {
            internal int EventIndex;
            internal double EventUT;
            internal long CaptureSequence;
            internal int RowIndex;
        }

        private static readonly Dictionary<string, ReachSeedSlot> seedByScope =
            new Dictionary<string, ReachSeedSlot>(StringComparer.Ordinal);

        internal static bool TryGet(string scopeKey, out ReachSeedSlot seed) => seedByScope.TryGetValue(scopeKey, out seed);

        internal static void Set(string scopeKey, ReachSeedSlot seed) => seedByScope[scopeKey] = seed;

        internal static void Remove(string scopeKey) => seedByScope.Remove(scopeKey);

        internal static readonly FieldInfo AltitudeThresholdField = ThresholdField(typeof(KSPAchievements.RecordsAltitude));
        internal static readonly FieldInfo DepthThresholdField = ThresholdField(typeof(KSPAchievements.RecordsDepth));
        internal static readonly FieldInfo SpeedThresholdField = ThresholdField(typeof(KSPAchievements.RecordsSpeed));
        internal static readonly FieldInfo DistanceThresholdField = ThresholdField(typeof(KSPAchievements.RecordsDistance));

        private static FieldInfo ThresholdField(Type type)
        {
            FieldInfo field = type.GetField("rewardThreshold",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return field != null && field.FieldType == typeof(double) ? field : null;
        }
    }
}
