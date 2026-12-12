using System.Collections.Generic;

// [ERS-exempt] reads every row Ledger.Actions physically holds: a capture number must stay
// above rows the effective ledger hides too, or a later row could reuse one.
namespace Parsek
{
    /// <summary>
    /// The real-time capture order of the career's game-state events and ledger rows
    /// (committed-value rule plan section 2.3, coordinator's definition of "a committed cost
    /// lies ahead"). A game-state event is stamped when it is captured
    /// (<see cref="GameStateStore.AddEvent"/>) and every row converted from it carries the
    /// event's value; a row written directly (a Space Center purchase, a strategy
    /// conversion, a rollout) is stamped when the ledger takes it
    /// (<see cref="Ledger.AddAction(GameAction, LedgerRowWriter)"/>).
    ///
    /// <para>The next value is one above everything the session has issued and everything
    /// the ledger and the event store hold, so a rewind that keeps committed future rows
    /// never reissues a lower number, and a load continues from the save's own rows. 0 means
    /// "no sequence" (an older save): such a row is not ahead of anything and nothing is
    /// ahead of it.</para>
    /// </summary>
    internal static class CaptureSequence
    {
        internal const string Key = CaptureSequenceCodec.Key;

        /// <summary>A row known to have no capture number (converted from an event an older
        /// build captured): never stamped, so it gets no floor and is ahead of nothing.</summary>
        internal const long Unsequenced = CaptureSequenceCodec.Unsequenced;

        private static long highWater;

        /// <summary>The next capture sequence (always above every value in use).</summary>
        internal static long Next()
        {
            RaiseHighWaterToInUse();
            highWater++;
            StockShadowTakeBack.NoteCaptureIssued(highWater);
            return highWater;
        }

        /// <summary>
        /// The highest capture number in use or issued, without issuing one: a time-travel
        /// load records it as its break (design 3.15 step 5), so every row captured before
        /// the load is at or below it and every row captured after is above.
        /// </summary>
        internal static long CurrentHighWater()
        {
            RaiseHighWaterToInUse();
            return highWater;
        }

        private static void RaiseHighWaterToInUse()
        {
            long inUse = MaxInUse();
            if (highWater < inUse)
                highWater = inUse;
        }

        /// <summary>
        /// The capture number a row converted from an event carries: the event's own, or
        /// <see cref="Unsequenced"/> when an older build captured the event without one. Such a
        /// row was captured before anything this build stamped, so stamping it at write would
        /// put it after a purchase made since the load (review of 2deaaa3, blocker 1).
        /// </summary>
        internal static long FromEvent(long eventCaptureSequence)
        {
            return eventCaptureSequence > 0 ? eventCaptureSequence : Unsequenced;
        }

        /// <summary>Stamps <paramref name="action"/> with the next value when it has none
        /// (0); a row marked <see cref="Unsequenced"/> is left as it is.</summary>
        internal static void StampIfMissing(GameAction action)
        {
            if (action != null && action.CaptureSequence == 0)
                action.CaptureSequence = Next();
        }

        /// <summary>
        /// Stamps the unstamped rows of one batch, earliest UT first (stable): a batch has no
        /// capture order of its own, and in UT order no row of it lies ahead of another.
        /// </summary>
        internal static int StampBatchIfMissing(IList<GameAction> batch)
        {
            if (batch == null || batch.Count == 0)
                return 0;
            var missing = new List<KeyValuePair<int, GameAction>>();
            for (int i = 0; i < batch.Count; i++)
            {
                var a = batch[i];
                if (a != null && a.CaptureSequence == 0)
                    missing.Add(new KeyValuePair<int, GameAction>(i, a));
            }
            if (missing.Count == 0)
                return 0;
            missing.Sort((x, y) =>
            {
                int c = x.Value.UT.CompareTo(y.Value.UT);
                return c != 0 ? c : x.Key.CompareTo(y.Key);
            });
            RaiseHighWaterToInUse();
            for (int i = 0; i < missing.Count; i++)
            {
                missing[i].Value.CaptureSequence = ++highWater;
                StockShadowTakeBack.NoteCaptureIssued(highWater);
            }
            return missing.Count;
        }

        private static long MaxInUse()
        {
            long result = 0;
            var rows = Ledger.Actions;
            for (int i = 0; i < rows.Count; i++)
            {
                var a = rows[i];
                if (a != null && a.CaptureSequence > result)
                    result = a.CaptureSequence;
            }
            var events = GameStateStore.Events;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].captureSequence > result)
                    result = events[i].captureSequence;
            }
            long breakFloor = MaxBreakHighWater(StockShadowTakeBack.Breaks);
            if (breakFloor > result)
                result = breakFloor;
            return result;
        }

        /// <summary>Pure: the largest capture high water among <paramref name="breaks"/>
        /// (0 for none). Every number issued after a break must be above it.</summary>
        internal static long MaxBreakHighWater(IReadOnlyList<TimelineBreak> breaks)
        {
            long result = 0;
            if (breaks == null)
                return 0;
            for (int i = 0; i < breaks.Count; i++)
            {
                if (breaks[i].CaptureHighWater > result)
                    result = breaks[i].CaptureHighWater;
            }
            return result;
        }

        /// <summary>
        /// The latest capture moment of everything captured after
        /// <paramref name="afterExclusive"/> and at or before <paramref name="throughInclusive"/>:
        /// every ledger row the ledger physically holds (<see cref="LedgerHeldWindow.CaptureMomentUT"/>)
        /// and every game-state event (its UT). NaN when nothing was. A time-travel load reads it
        /// as the last moment of the timeline it leaves (<see cref="TimelineBreak.LastMomentUT"/>).
        /// </summary>
        internal static double LastCaptureMomentBetween(long afterExclusive, long throughInclusive)
        {
            return LastCaptureMomentBetween(Ledger.Actions, GameStateStore.Events, afterExclusive, throughInclusive);
        }

        /// <summary>Pure core of <see cref="LastCaptureMomentBetween(long, long)"/>.</summary>
        internal static double LastCaptureMomentBetween(
            IReadOnlyList<GameAction> rows, IReadOnlyList<GameStateEvent> events,
            long afterExclusive, long throughInclusive)
        {
            double result = double.NaN;
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    GameAction a = rows[i];
                    if (a == null || a.CaptureSequence <= afterExclusive || a.CaptureSequence > throughInclusive)
                        continue;
                    result = Later(result, LedgerHeldWindow.CaptureMomentUT(a));
                }
            }
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    long c = events[i].captureSequence;
                    if (c <= afterExclusive || c > throughInclusive)
                        continue;
                    result = Later(result, events[i].ut);
                }
            }
            return result;
        }

        private static double Later(double current, double candidate)
        {
            if (double.IsNaN(candidate) || double.IsInfinity(candidate))
                return current;
            return double.IsNaN(current) || candidate > current ? candidate : current;
        }

        /// <summary>Parses a saved value: a positive number, <see cref="Unsequenced"/> for any
        /// negative one, 0 ("none yet") when absent or unreadable.</summary>
        internal static long Parse(string value) => CaptureSequenceCodec.Parse(value);

        internal static void ResetForTesting()
        {
            highWater = 0;
        }
    }
}
