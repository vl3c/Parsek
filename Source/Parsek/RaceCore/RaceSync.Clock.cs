using System;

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
        /// sign for a rival, or two PCs that were fast for an evening would hold each other there.
        /// </summary>
        private static DateTime? SlowClockTime(SyncInputs inputs, DateTime now)
        {
            if (!IsBeforeOwnNewest(inputs, now))
                return null;
            DateTime? theirs = inputs.Memory.Rivals.NewestStampByClock();
            if (!(theirs > now + MaxStampAhead))
                return null;
            DateTime own = inputs.Mirror.Latest.ExportedRealTime, latest = theirs > own ? theirs.Value : own;
            return KeepRule.IsAfterEnd(latest, EndOf(inputs)) ? latest : (DateTime?)null;
        }

        /// <summary>The end is still to come by the clock, which reads a time before the own newest standing.</summary>
        private static bool IsBeforeOwnNewest(SyncInputs inputs, DateTime now)
        {
            DateTime? end = EndOf(inputs);
            return end.HasValue && !KeepRule.IsAfterEnd(now, end) && inputs.Mirror?.Latest?.ExportedRealTime > now + MaxStampAhead;
        }
    }
}
