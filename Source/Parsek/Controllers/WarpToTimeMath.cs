using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Pure helpers for the Timeline "Warp to time" control: KSP-calendar date -> UT
    /// conversion, integer field parsing/validation, and the warp-plan decision. All
    /// methods are deterministic and Unity-free so they can be unit-tested directly.
    /// </summary>
    internal static class WarpToTimeMath
    {
        /// <summary>
        /// Minimum |target - now| (seconds) for a warp to do anything. Anything within
        /// this band is treated as "already at target" (no-op). Matches
        /// <see cref="TimeJumpManager.IsValidJump"/> which aborts a forward jump unless
        /// target &gt; current, so a sub-second residual never reaches ExecuteForwardJump.
        /// </summary>
        internal const double AtTargetEpsilonSeconds = 1.0;

        internal enum WarpFieldKind { Year, Day, Hour, Minute }

        internal enum WarpPlanKind { ForwardOnly, RewindThenForward, AtTarget, Unreachable }

        internal readonly struct WarpPlan
        {
            internal WarpPlan(WarpPlanKind kind, bool requiresFlightExit,
                bool landsAtTimelineStart, string reason)
            {
                Kind = kind;
                RequiresFlightExit = requiresFlightExit;
                LandsAtTimelineStart = landsAtTimelineStart;
                Reason = reason ?? "";
            }

            internal WarpPlanKind Kind { get; }
            /// <summary>True when in flight: save the recording and return to KSC first.</summary>
            internal bool RequiresFlightExit { get; }
            /// <summary>RewindThenForward to the earliest launch (target precedes all launches);
            /// no forward jump follows.</summary>
            internal bool LandsAtTimelineStart { get; }
            /// <summary>Reason for AtTarget / Unreachable (disabled-button tooltip).</summary>
            internal string Reason { get; }
        }

        /// <summary>
        /// Converts a KSP-calendar date (Year 1 / Day 1 = game start, UT 0) to UT seconds.
        /// Year/Day are 1-based; values of 0 or below are treated as 1 (game start).
        /// Hour/Minute are added arithmetically (overflow rolls over, e.g. Hour 30 = +1d 6h),
        /// so a caller need not know how many hours the day has.
        /// Follows the game's current calendar (<see cref="ParsekTimeFormat.Calendar"/>). On a
        /// stock calendar this is the exact inverse of the date the game prints; on a mod's it
        /// is made so by <see cref="MatchPrintedDate"/>.
        /// </summary>
        internal static double ComputeTargetUT(int year, int day, int hour, int minute)
        {
            GameCalendar cal = ParsekTimeFormat.Calendar;
            double ut = ComputeCalendarUT(cal, year, day, hour, minute);
            if (!cal.FromMod)
                return ut;

            double matched = MatchPrintedDate(ut, cal, ParsekTimeFormat.PrintGameDate);
            if (matched != ut)
                ParsekLog.VerboseRateLimited("WarpTime", "modded-date-match", string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Modded calendar date Y{0} D{1} {2}:{3:00} moved to the UT the game prints it for: {4:R} -> {5:R}",
                    year, day, hour, minute, ut, matched));
            return matched;
        }

        /// <summary>The date by whole unit lengths, counted from Year 1 / Day 1 at UT 0. Pure.</summary>
        internal static double ComputeCalendarUT(GameCalendar cal, int year, int day, int hour, int minute)
        {
            int y = year < 1 ? 1 : year;
            int d = day < 1 ? 1 : day;
            int h = hour < 0 ? 0 : hour;
            int m = minute < 0 ? 0 : minute;

            return (y - 1) * (double)cal.Year
                 + (d - 1) * (double)cal.Day
                 + h * (double)cal.Hour
                 + m * (double)cal.Minute;
        }

        /// <summary>
        /// The fields of a date, all of its days counted in the first year, up to a minute late:
        /// <see cref="ComputeCalendarUT"/> of them is never before <paramref name="ut"/>. Pure.
        /// </summary>
        internal static void SplitFromFirstYear(GameCalendar cal, double ut, out int day, out int hour, out int minute)
        {
            long seconds = (long)Math.Ceiling(Math.Max(0.0, ut));
            day = (int)Math.Min(int.MaxValue, seconds / cal.Day + 1);
            hour = (int)(seconds % cal.Day / cal.Hour);
            // 60 of an hour of 60 are the next hour's first.
            minute = (int)((seconds % cal.Day % cal.Hour + cal.Minute - 1) / cal.Minute);
        }

        // Each round removes the whole difference between the printed and the wanted date, so a
        // date the calendar has is met in two or three; the rest is slack for an odd year end.
        private const int MatchPrintedDateRounds = 8;

        /// <summary>
        /// Moves <paramref name="calendarUT"/> to a UT the game prints as the date it stands for.
        /// A mod's formatter hands out its lengths as whole seconds while it may count in
        /// fractions, and may number its first year otherwise, so the whole-length sum can
        /// print as another minute or another year. Returns the input when it already prints
        /// right, when the print is not a year, day, hour and minute (a calendar with months),
        /// or when no UT from the game's start on prints that date. Pure over
        /// <paramref name="printDate"/>.
        /// </summary>
        internal static double MatchPrintedDate(double calendarUT, GameCalendar cal, Func<double, string> printDate)
        {
            // Split again, so an overflowing hour or day is compared as the date it rolls to.
            cal.Split((long)calendarUT, out long years, out long days, out long hours, out long minutes, out _);
            double ut = calendarUT;
            for (int i = 0; i < MatchPrintedDateRounds; i++)
            {
                if (ut < 0.0 || !TryReadPrintedDate(printDate(ut),
                        out int year, out int day, out int hour, out int minute))
                    return calendarUT;
                if (year == years + 1 && day == days + 1 && hour == hours && minute == minutes)
                    return ut;
                ut += (years + 1 - year) * (double)cal.Year
                    + (days + 1 - day) * (double)cal.Day
                    + (hours - hour) * (double)cal.Hour
                    + (minutes - minute) * (double)cal.Minute;
            }
            return calendarUT;
        }

        /// <summary>
        /// Reads a printed date holding exactly four numbers as year, day, hour, minute (stock's
        /// "Y1, D05, 2:14" in any language). False on any other count. Pure.
        /// </summary>
        internal static bool TryReadPrintedDate(string text,
            out int year, out int day, out int hour, out int minute)
        {
            year = day = hour = minute = 0;
            if (string.IsNullOrEmpty(text))
                return false;
            var numbers = new int[4];
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                    continue;
                int start = i;
                while (i < text.Length && text[i] >= '0' && text[i] <= '9')
                    i++;
                if (count == numbers.Length || !int.TryParse(text.Substring(start, i - start),
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out numbers[count]))
                    return false;
                count++;
            }
            if (count != numbers.Length)
                return false;
            year = numbers[0];
            day = numbers[1];
            hour = numbers[2];
            minute = numbers[3];
            return true;
        }

        /// <summary>
        /// Parses a draft string into a validated integer field value. Returns false for
        /// non-integer / empty input (caller keeps the prior committed value). Year/Day
        /// floor at 1; Hour/Minute floor at 0.
        /// </summary>
        internal static bool TryParseField(WarpFieldKind kind, string draft, out int value)
        {
            value = (kind == WarpFieldKind.Year || kind == WarpFieldKind.Day) ? 1 : 0;
            if (string.IsNullOrWhiteSpace(draft))
                return false;

            if (!int.TryParse(draft.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int parsed))
                return false;

            switch (kind)
            {
                case WarpFieldKind.Year:
                case WarpFieldKind.Day:
                    value = parsed < 1 ? 1 : parsed;
                    break;
                default:
                    value = parsed < 0 ? 0 : parsed;
                    break;
            }
            return true;
        }

        /// <summary>
        /// Pure rewind-target selection. Given the StartUTs of candidate launches (each owning
        /// a usable rewind save), returns the index to rewind to: the candidate with the
        /// greatest StartUT &lt;= targetUT (nearest prior launch), or, when none qualifies
        /// (target precedes all launches), the candidate with the smallest StartUT (earliest
        /// launch = start of the timeline, with <paramref name="landsAtTimelineStart"/> set).
        /// Returns -1 when there are no candidates.
        /// </summary>
        internal static int SelectRewindTargetIndex(
            IReadOnlyList<double> startUTs, double targetUT, out bool landsAtTimelineStart)
        {
            landsAtTimelineStart = false;
            if (startUTs == null || startUTs.Count == 0)
                return -1;

            int nearestPrior = -1;
            int earliest = -1;
            for (int i = 0; i < startUTs.Count; i++)
            {
                if (earliest < 0 || startUTs[i] < startUTs[earliest])
                    earliest = i;
                if (startUTs[i] <= targetUT
                    && (nearestPrior < 0 || startUTs[i] > startUTs[nearestPrior]))
                    nearestPrior = i;
            }

            if (nearestPrior >= 0)
                return nearestPrior;

            landsAtTimelineStart = true;
            return earliest;
        }

        /// <summary>
        /// Decides what the warp button should do for the given target relative to now.
        /// <paramref name="hasRewindTarget"/> = a rewind-target launch was resolved
        /// (nearest-prior OR earliest fallback). <paramref name="landsAtTimelineStart"/> =
        /// that target is the earliest launch and is itself after targetUT (so no forward
        /// jump will follow). Recording state does NOT gate: the flight flow commits the
        /// recording as part of the exit.
        /// </summary>
        internal static WarpPlan DecideWarpPlan(
            double targetUT, double currentUT, bool inFlight,
            bool hasRewindTarget, bool landsAtTimelineStart,
            double latestResumeUT = double.NaN)
        {
            if (targetUT > currentUT + AtTargetEpsilonSeconds)
                return new WarpPlan(WarpPlanKind.ForwardOnly, inFlight, false, "");

            if (Math.Abs(targetUT - currentUT) <= AtTargetEpsilonSeconds)
                return new WarpPlan(WarpPlanKind.AtTarget, false, false,
                    "Already at this time");

            // A date before the save's latest reinstall cannot be gone back to (owner ruling 7,
            // 2026-12-18), whatever launch save exists.
            if (UninstallGapTakeover.IsBeforeReinstall(targetUT, latestResumeUT))
                return new WarpPlan(WarpPlanKind.Unreachable, false, false,
                    UninstallGapTakeover.BeforeReinstallReason);

            // targetUT < currentUT - epsilon
            if (hasRewindTarget)
                return new WarpPlan(WarpPlanKind.RewindThenForward, inFlight,
                    landsAtTimelineStart, "");

            return new WarpPlan(WarpPlanKind.Unreachable, false, false,
                "No launch save to rewind to");
        }
    }
}
