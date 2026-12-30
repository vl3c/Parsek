using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Keeps other mods' own progress on the timeline (todo MOD-PROGRESS-RETURNS-ON-ITS-DATE;
    /// the rule of the stock resource scans, owner ruling 2026-10-06, for state a mod keeps in
    /// its own save node). Game rule: after a rewind a map or a find is as it was at that date,
    /// and each part returns on the date it was first made. Getting it earlier is allowed.
    ///
    /// <para>One polled keeper does both halves, in every scene the mod is live in. The clock
    /// passing a <see cref="GameActionType.ModProgress"/> row merges it into the mod, add-only;
    /// what the mod then has over everything the rows gave becomes a new row, dated at the poll
    /// that saw it, so a date can be late by a poll and never early. After a load the rows up to
    /// the clock are the known state, so progress no row holds (made before this version, or
    /// with Parsek off) is filed at the load's date.</para>
    ///
    /// <para>Growth too small for a row of its own waits, and is written before anything that
    /// leaves this world behind: <see cref="Flush"/> runs at every save and before a rewind or a
    /// Re-Fly captures the ledger. A revert and a load back in time do not flush: there the
    /// progress is undone with the flight.</para>
    /// </summary>
    internal static class ModProgressKeeper
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Real seconds between two polls.</summary>
        internal const float PollIntervalSeconds = 0.25f;

        /// <summary>A poll goes on to the next subject only while it has used less than this.</summary>
        internal const double PollBudgetMs = 0.5;

        /// <summary>What the keeper holds about one mod between two loads.</summary>
        internal sealed class Track
        {
            /// <summary>The rows up to <see cref="AppliedUT"/> are in the mod and in <see cref="Known"/>.</summary>
            internal bool Seeded;
            internal double AppliedUT = double.NegativeInfinity;

            /// <summary>Per subject, everything the rows hold (applied or written).</summary>
            internal readonly Dictionary<string, object> Known = new Dictionary<string, object>(StringComparer.Ordinal);

            internal int NextSubject;

            /// <summary>The effective rows <see cref="NextRowUT"/> was read from: a new list
            /// object when the ledger, a tombstone or a supersede changed.</summary>
            internal object RowsRead;
            internal double NextRowUT = double.PositiveInfinity;
        }

        private static readonly IModProgressAdapter[] adapters =
        {
            ScanSatProgressAdapter.Instance, ResearchBodiesProgressAdapter.Instance,
            ScrapYardPartsAdapter.Instance, ScrapYardBuildsAdapter.Instance
        };
        internal static IModProgressAdapter[] AdaptersForTesting;

        private static readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>(StringComparer.Ordinal);
        private static float lastPollRealtime = float.NegativeInfinity;

        /// <summary>
        /// Polls left without reading or writing anything after a Re-Fly attempt was undone: the
        /// mods still hold what the attempt made until the load that follows. At 0 with no load
        /// (it failed, and the player flies on) the mods are read anew, as after a load.
        /// </summary>
        private static int pollsHeld;
        internal const int PollsHeldAfterUndo = 20;

        /// <summary>The effective rows; null reads <see cref="EffectiveState.ComputeELS"/>.</summary>
        internal static Func<IEnumerable<GameAction>> RowsForTesting;

        // Runs at the first load of the process (OnScenarioLoad), before any rewind can be made.
        static ModProgressKeeper()
        {
            ModProgressHooks.LedgerLeaving += Flush;
            ModProgressHooks.ReFlyAttemptUndone += (sessionId, why) => DropRowsOfReFlySession(sessionId, why);
        }

        private static IModProgressAdapter[] Adapters => AdaptersForTesting ?? adapters;

        /// <summary>A load replaced the world: every mod's rows are applied again from the start
        /// when the clock is trusted and the mod is live.</summary>
        internal static void OnScenarioLoad()
        {
            tracks.Clear();
            pollsHeld = 0;
            lastPollRealtime = float.NegativeInfinity;
        }

        internal static void ResetForTesting()
        {
            OnScenarioLoad();
            AdaptersForTesting = null;
            RowsForTesting = null;
        }

        internal static Track TrackForTesting(string modId)
        {
            Track t;
            return tracks.TryGetValue(modId, out t) ? t : null;
        }

        /// <summary>The scenario's per-frame hook, past the inert-game gate.</summary>
        internal static void Tick(double liveUT, float realtime)
        {
            if (Adapters.Length == 0)
                return;
            if (realtime - lastPollRealtime < PollIntervalSeconds && realtime >= lastPollRealtime)
                return;
            lastPollRealtime = realtime;
            if (pollsHeld > 0)
            {
                if (--pollsHeld > 0)
                    return;
                tracks.Clear();
                ParsekLog.Info(ModProgressRows.Tag, "no load followed the undone re-fly - what the mods hold is read again");
            }
            Run(() => liveUT, everything: false, why: "poll");
        }

        /// <summary>Writes every bit of progress not yet in a row; see the class remarks.</summary>
        internal static void Flush(string why)
        {
            if (Adapters.Length == 0 || pollsHeld > 0)
                return;
            Run(CommittedFutureIndexCache.CurrentUT, everything: true, why: why);
        }

        /// <summary>
        /// Looks at the mods named in <paramref name="modIds"/> right now, around something a
        /// patch saw one of them do: once before it, so that what the mod held already is not
        /// taken for new, and once after it. With <paramref name="recovery"/> what is new is the
        /// recovered flight's (<see cref="RecoveryDispatchScope"/>), else no flight's.
        /// </summary>
        internal static void Look(string why, bool recovery, params string[] modIds)
        {
            if (pollsHeld > 0)
                return;
            Run(CommittedFutureIndexCache.CurrentClockUT, everything: true, why: why, only: modIds, recovery: recovery);
        }

        private static void Run(Func<double> liveClock, bool everything, string why,
            string[] only = null, bool recovery = false)
        {
            // An unreadable ledger is held as it is: nothing to apply, nowhere to write.
            if (Ledger.IsHeldUnreadable)
                return;
            double clockUT = CommittedMilestoneReach.ResolveTrustedLiveClockUT(liveClock);
            if (!CommittedMilestoneReach.IsRealClock(clockUT))
                return;
            double rawClockUT = clockUT;
            clockUT = LedgerHeldWindow.ResolveLedgerNowUT(clockUT);

            IModProgressAdapter[] all = Adapters;
            for (int i = 0; i < all.Length; i++)
            {
                if (only != null && Array.IndexOf(only, all[i].ModId) < 0)
                    continue;
                try
                {
                    Step(all[i], clockUT, everything, why, only != null ? rawClockUT : double.NaN, recovery);
                }
                catch (Exception ex)
                {
                    ParsekLog.WarnRateLimited(ModProgressRows.Tag, "step-threw|" + all[i].ModId,
                        $"{all[i].ModId}: {why} threw {ex.GetType().Name}: {ex.Message}", 30.0);
                }
            }
        }

        /// <param name="seenUT">The clock of an act a patch saw (<see cref="Look"/>), which dates
        /// its rows even behind the ledger's held-through UT: a revert to the launch keeps the
        /// rows up to the launch's own clock. NaN at a poll.</param>
        private static void Step(IModProgressAdapter adapter, double clockUT, bool everything, string why,
            double seenUT, bool recovery)
        {
            Dictionary<string, object> live;
            if (!adapter.TryReadLive(out live) || live == null)
                return;

            Track track;
            if (!tracks.TryGetValue(adapter.ModId, out track))
                tracks[adapter.ModId] = track = new Track();
            if (track.Seeded && clockUT < track.AppliedUT)
            {
                ParsekLog.Info(ModProgressRows.Tag,
                    $"{adapter.ModId}: the clock went back from {track.AppliedUT.ToString("F1", IC)} to " +
                    $"{clockUT.ToString("F1", IC)} without a load - the rows are applied again from the start");
                tracks[adapter.ModId] = track = new Track();
            }

            bool first = !track.Seeded;
            var timeline = adapter as IModTimelineAdapter;
            timeline?.Begin(clockUT, first);
            if (ApplyDueRows(adapter, timeline, track, clockUT, why) && !adapter.TryReadLive(out live))
                return;
            Capture(adapter, track, live, clockUT, everything, first, why, seenUT, recovery);
        }

        /// <summary>Merges the rows the clock passed since the last step into the mod. True when
        /// the mod's data changed.</summary>
        private static bool ApplyDueRows(IModProgressAdapter adapter, IModTimelineAdapter timeline, Track track,
            double clockUT, string why)
        {
            IEnumerable<GameAction> effective = RowsForTesting != null ? RowsForTesting() : EffectiveState.ComputeELS();
            int unreadable;
            int heldBack = 0;
            if (!ReferenceEquals(track.RowsRead, effective))
            {
                track.RowsRead = effective;
                if (timeline != null)
                    heldBack = timeline.SetAhead(ModProgressRows.Fold(adapter,
                        ModProgressRows.CollectRows(effective, adapter.ModId, clockUT, double.PositiveInfinity,
                            CommittedMilestoneReach.ResolveSuppressedRecordingIds()), out unreadable));
                track.NextRowUT = ModProgressRows.NextRowUTAfter(effective, adapter.ModId, track.AppliedUT);
            }
            bool first = !track.Seeded;
            if (!first && track.NextRowUT > clockUT)
            {
                track.AppliedUT = clockUT;
                return heldBack > 0;
            }

            List<GameAction> rows = ModProgressRows.CollectRows(effective, adapter.ModId, track.AppliedUT, clockUT,
                CommittedMilestoneReach.ResolveSuppressedRecordingIds());
            Dictionary<string, object> states = ModProgressRows.Fold(adapter, rows, out unreadable);
            int changed = states.Count > 0 ? adapter.MergeIntoLive(states) : 0;
            foreach (KeyValuePair<string, object> kv in states)
                Absorb(adapter, track, kv.Key, kv.Value);

            if (first)
                AbsorbUncommitted(adapter, track, clockUT);
            track.Seeded = true;
            track.AppliedUT = clockUT;
            track.RowsRead = null;

            if (unreadable > 0)
                ParsekLog.WarnRateLimited(ModProgressRows.Tag, "unreadable|" + adapter.ModId,
                    $"{adapter.ModId}: {unreadable.ToString(IC)} of {rows.Count.ToString(IC)} row(s) hold a payload this build cannot read", 60.0);
            string line = $"{adapter.ModId}: applied rows={rows.Count.ToString(IC)} subjects={states.Count.ToString(IC)} " +
                $"changed={changed.ToString(IC)} clock={clockUT.ToString("F1", IC)} first={(first ? "yes" : "no")} ({why})";
            if (first || changed > 0)
                ParsekLog.Info(ModProgressRows.Tag, line);
            else
                ParsekLog.VerboseRateLimited(ModProgressRows.Tag, "applied|" + adapter.ModId, line);
            return changed > 0 || heldBack > 0;
        }

        /// <summary>
        /// Progress of a flight whose tree waits for its commit across a load is an event with no
        /// row yet. It is known, or the first look would file it again with no flight, and a
        /// Re-Fly that replaces the flight would leave that copy behind.
        /// </summary>
        private static void AbsorbUncommitted(IModProgressAdapter adapter, Track track, double clockUT)
        {
            string prefix = adapter.ModId + "/";
            RecordingTree pending = PendingTreeSlot.PendingTree;
            if (pending == null)
                return;
            IReadOnlyList<GameStateEvent> events = GameStateStore.Events;
            for (int i = 0; i < events.Count; i++)
            {
                GameStateEvent evt = events[i];
                if (evt.eventType != GameStateEventType.ModProgressMade || !(evt.ut <= clockUT)
                    || string.IsNullOrEmpty(evt.recordingId) || evt.key == null
                    || !evt.key.StartsWith(prefix, StringComparison.Ordinal)
                    || !pending.Recordings.ContainsKey(evt.recordingId))
                    continue;
                object part;
                if (adapter.TryDecode(GameStateEventDisplay.ExtractDetailField(evt.detail, "payload"), out part) && part != null)
                    Absorb(adapter, track, evt.key.Substring(prefix.Length), part);
            }
        }

        /// <summary><paramref name="first"/>: the first look after a load. What it finds was not
        /// made now, only not on the timeline yet, so its rows get no Timeline text and no
        /// flight; it looks at every subject, so a later look finds new progress alone.</summary>
        private static void Capture(IModProgressAdapter adapter, Track track, Dictionary<string, object> live,
            double clockUT, bool everything, bool first, string why, double seenUT, bool recovery)
        {
            if (live.Count == 0)
                return;
            var subjects = new List<string>(live.Keys);
            bool all = everything || first;
            int start = all ? 0 : track.NextSubject % subjects.Count;
            Stopwatch budget = all ? null : Stopwatch.StartNew();
            int looked = 0;
            int written = 0;
            for (; looked < subjects.Count; looked++)
            {
                if (looked > 0 && budget != null && budget.Elapsed.TotalMilliseconds >= PollBudgetMs)
                    break;
                string subject = subjects[(start + looked) % subjects.Count];
                if (live[subject] != null && CaptureSubject(adapter, track, subject, live[subject], clockUT, everything, first, why, seenUT, recovery))
                    written++;
            }
            track.NextSubject = (start + looked) % subjects.Count;
            if (everything)
                ParsekLog.VerboseRateLimited(ModProgressRows.Tag, "flush|" + adapter.ModId,
                    $"{adapter.ModId}: flush ({why}) subjects={subjects.Count.ToString(IC)} rows={written.ToString(IC)}");
        }

        private static bool CaptureSubject(IModProgressAdapter adapter, Track track, string subject, object live,
            double clockUT, bool everything, bool first, string why, double seenUT, bool recovery)
        {
            object known;
            track.Known.TryGetValue(subject, out known);
            bool cleared = known != null && adapter.IsCleared(subject, known, live);
            object part = cleared
                ? adapter.Merge(live, null)
                : adapter.Diff(subject, known, live, everything);
            if (part == null)
                return false;

            // Known first: a part that cannot be written is reported once, not at every poll.
            if (cleared)
                track.Known[subject] = part;
            else
                Absorb(adapter, track, subject, part);

            string payload = adapter.Encode(part);
            string label = cleared || first ? null : adapter.Label(subject, part);
            if (!ModProgressRows.IsSafeText(payload) || !ModProgressRows.IsSafeText(subject)
                || (label != null && !ModProgressRows.IsSafeText(label)))
            {
                ParsekLog.Warn(ModProgressRows.Tag,
                    $"{adapter.ModId}: progress about '{subject}' not kept: its text would not survive a save");
                return false;
            }

            // A look dates its rows by the clock itself (see Step).
            bool atSeenUT = !double.IsNaN(seenUT);
            double rowUT = atSeenUT ? seenUT : clockUT;
            ModProgressOwner owner = cleared || first ? ModProgressOwner.NoFlight
                : recovery ? ModProgressOwner.LiveFlight : adapter.Owner(subject, part);
            ParsekLog.Info(ModProgressRows.Tag,
                $"{adapter.ModId}: {(cleared ? "reset" : "progress")} subject='{subject}' owner={owner} " +
                $"ut={rowUT.ToString("F1", IC)} chars={payload.Length.ToString(IC)} label='{label ?? ""}' ({why})");
            if (owner == ModProgressOwner.LiveFlight)
                GameStateRecorder.OnModProgressMade(rowUT, adapter.ModId, subject, payload, label);
            else
                LedgerOrchestrator.AddUnownedModProgressRow(new GameAction
                {
                    UT = rowUT,
                    Type = GameActionType.ModProgress,
                    ModId = adapter.ModId,
                    ModSubject = subject,
                    ModPayload = payload,
                    ModProgressClear = cleared,
                    ModLabel = label,
                    ModReFlySessionId = CommittedMilestoneReach.ActiveReFlySessionId()
                }, atItsOwnUT: atSeenUT);
            return true;
        }

        private static void Absorb(IModProgressAdapter adapter, Track track, string subject, object part)
        {
            object known;
            track.Known.TryGetValue(subject, out known);
            track.Known[subject] = adapter.Merge(known, part);
        }

        /// <summary>
        /// A Re-Fly attempt was thrown away and its world is about to be: the rows no flight owns
        /// that were made during it go with it (the attempt's own rows are tagged and go with
        /// its recordings), and nothing more is read from this world.
        /// </summary>
        internal static int DropRowsOfReFlySession(string sessionId, string why)
        {
            if (string.IsNullOrEmpty(sessionId))
                return 0;
            pollsHeld = PollsHeldAfterUndo;
            int dropped = Ledger.RemoveWhere(
                a => a.Type == GameActionType.ModProgress && string.Equals(a.ModReFlySessionId, sessionId, StringComparison.Ordinal),
                "mod progress of discarded re-fly " + sessionId).Count;
            if (dropped > 0)
                ParsekLog.Info(ModProgressRows.Tag,
                    $"dropped {dropped.ToString(IC)} row(s) made during the discarded re-fly sess={sessionId} ({why})");
            return dropped;
        }
    }
}
