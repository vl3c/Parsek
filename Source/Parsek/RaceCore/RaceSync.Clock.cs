using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // A PC clock that was set back after the end of the game (design 7.10, "A clock set back").
    internal static partial class RaceSync
    {
        /// <summary>
        /// Nothing goes out: the clock reads a time before the own newest standing, and only the rivals' newest ones say
        /// whether it is slow now or was fast then.
        /// </summary>
        internal const string ReasonClockUnsure = "clock-unsure";

        private static readonly TimeSpan RivalAhead = TimeSpan.FromDays(1);

        /// <summary>
        /// The time that the ends of the game go by: the PC's clock, unless <see cref="SlowClockTime"/> knows better. Not for how long
        /// something takes or lies there.
        /// </summary>
        internal static DateTime GameTime(IRaceClock clock, SyncInputs inputs)
        {
            DateTime now = clock.UtcNow;
            return SlowClockTime(inputs, now) ?? now;
        }

        /// <summary>
        /// When this player's own newest standing and a rival's are both dated later than the clock, and one of them after the end that
        /// the clock has still to come to, the clock is slow, and the later date holds. Null otherwise: one date alone, or two
        /// rivals', can as well come from a clock that was fast. A standing that was dated this way itself is no
        /// sign, for a rival or for this player: two PCs that were fast for an evening would hold each other there, and one that was
        /// slow for an evening would hold itself. A rival's date from before the end has to be a day later: many clocks are off by hours.
        /// </summary>
        private static DateTime? SlowClockTime(SyncInputs inputs, DateTime now)
        {
            if (!IsBeforeOwnNewest(inputs, now))
                return null;
            DateTime? end = EndOf(inputs), theirs = inputs.Memory.Rivals.NewestStampByClock();
            if (theirs == null || theirs <= now + (KeepRule.IsAfterEnd(theirs.Value, end) ? MaxStampAhead : RivalAhead))
                return null;
            DateTime own = inputs.Mirror.Latest.StampByClock, latest = theirs > own ? theirs.Value : own;
            return KeepRule.IsAfterEnd(latest, end) ? latest : (DateTime?)null;
        }

        /// <summary>The end is still to come by the clock, which reads a time before the own newest standing.</summary>
        private static bool IsBeforeOwnNewest(SyncInputs inputs, DateTime now)
        {
            DateTime? end = EndOf(inputs);
            return end.HasValue && !KeepRule.IsAfterEnd(now, end) && inputs.Mirror?.Latest?.StampByClock > now + MaxStampAhead;
        }

        /// <summary>
        /// The export comes before the look at the rivals, and a wrong date that went out cannot be taken back: while the clock is
        /// unsure it waits for the first look. What was flown until then was flown without the news of that look, and "no
        /// retakes" asks for that, so it is noted.
        /// </summary>
        private static string HoldForClock(SyncPorts ports, SyncInputs inputs)
        {
            SyncMemory memory = inputs.Memory;
            // What was read while the clock was right says nothing of the time since.
            if (!IsBeforeOwnNewest(inputs, ports.Clock.UtcNow))
                memory.RivalsSeen = false;
            else if (!memory.RivalsSeen)
                return WaitForLook(ports, inputs);
            return null;
        }

        private static string WaitForLook(SyncPorts ports, SyncInputs inputs)
        {
            SyncMemory memory = inputs.Memory;
            var seen = new Standing();
            memory.Rivals.AddReceipts(ports, PlayerOf(inputs), seen);
            // A part of a look that did not come to its end is news too.
            if (memory.WaitedWith == null || memory.WaitedWith.Seen.Count == seen.Seen.Count && !memory.WaitedWith.Seen.Except(seen.Seen).Any())
            {
                memory.WaitedWith = seen;
                memory.Waited = new HashSet<string>(memory.FirstSeenUtc.Keys, StringComparer.Ordinal);
            }
            return ReasonClockUnsure;
        }

        /// <summary>What the player had seen of the rivals when the newest of these changes was made.</summary>
        private static void AddReceipts(SyncPorts ports, SyncInputs inputs, List<string> changes, Standing next)
        {
            SyncMemory memory = inputs.Memory;
            if (memory.WaitedWith == null || changes.Count == 0 || !changes.TrueForAll(memory.Waited.Contains))
            {
                memory.Rivals.AddReceipts(ports, PlayerOf(inputs), next);
                return;
            }
            foreach (KeyValuePair<string, int> seen in memory.WaitedWith.Seen)
            {
                next.Seen[seen.Key] = seen.Value;
                next.SeenProofs[seen.Key] = memory.WaitedWith.SeenProofs[seen.Key];
            }
        }

        /// <param name="later"><see cref="SlowClockTime"/>. A change can have been seen first by the slow clock, so its own time does not count then.</param>
        private static void StampNext(Standing next, List<string> changes, Standing latest, SyncMemory memory, DateTime now, DateTime? later)
        {
            next.ExportedRealTime = later ?? Stamp(changes, latest, memory, now);
            if (later.HasValue)
                next.LastByClock = latest.StampByClock;
        }
    }
}
