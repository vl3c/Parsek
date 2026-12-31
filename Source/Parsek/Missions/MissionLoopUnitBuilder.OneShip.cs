using System;
using System.Globalization;

namespace Parsek
{
    // A loop that sent copies of its flight one after the other, near one planet and with an interval nobody set, and now
    // flies one ship at a time (owner ruling 2026-12-25): how the copies under way are finished.
    internal static partial class MissionLoopUnitBuilder
    {
        // The same ship in the air at that time, whose run ends alike, and the same next one, launched alike.
        private static bool SameLaunchesFrom(in GhostPlaybackLogic.LoopUnit before, in GhostPlaybackLogic.LoopUnit unit, double fromUT)
        {
            bool several = GhostPlaybackLogic.OverlapsItself(before);
            if (several != GhostPlaybackLogic.OverlapsItself(unit) || TurnsToMoon(before) != TurnsToMoon(unit)
                || before.ReaimPlan.HasValue != unit.ReaimPlan.HasValue)
                return false;
            double next = GhostPlaybackLogic.NextLoopLaunchUT(before, fromUT), now = GhostPlaybackLogic.NextLoopLaunchUT(unit, fromUT);
            return (Math.Abs(next - now) <= SameLaunchSeconds || (double.IsNaN(next) && double.IsNaN(now)))
                && (several ? Math.Abs(before.OverlapCadenceSeconds - unit.OverlapCadenceSeconds) <= SameLaunchSeconds : SameRunAt(before, unit, fromUT) && EndsAlike(before, unit, fromUT));
        }

        // Between planets the ship that is up is drawn as it left, whenever it ends (KeepsTheLaunches).
        private static bool EndsAlike(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b, double atUT)
            => a.ReaimPlan.HasValue || !TryGetRunUnderWay(a, atUT, out _, out double endUT) || !TryGetRunUnderWay(b, atUT, out _, out double otherUT)
                || Math.Abs(endUT - otherUT) <= SameClockAtSeconds;

        // One ship at a time by both, or several that leave equally often.
        private static bool AsManyAtOnce(in GhostPlaybackLogic.LoopUnit before, in GhostPlaybackLogic.LoopUnit unit)
        {
            bool several = GhostPlaybackLogic.OverlapsItself(before);
            return several == GhostPlaybackLogic.OverlapsItself(unit)
                && (!several || Math.Abs(before.OverlapCadenceSeconds - unit.OverlapCadenceSeconds) <= SameLaunchSeconds);
        }

        /// <summary>
        /// The hand-over of a loop that sent copies of its flight one after the other and now flies one ship at a time:
        /// every ship under way at <paramref name="fromUT"/> flies to its end, no other one leaves meanwhile, and the first
        /// launch of today's timing comes when the last of them is over. A loop whose copies are no even row keeps the clock it
        /// has (<paramref name="TryKeepEarlier"/>) until it is switched on again: a ship is never dropped.
        /// </summary>
        private static bool TryFinishAllShips(
            Mission mission, UnitBuild Build, EarlierBuild TryKeepEarlier, in GhostPlaybackLogic.LoopUnit earlier, double fromUT,
            out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray)
        {
            double step = earlier.OverlapCadenceSeconds, span = GhostPlaybackLogic.PlayedSpanSeconds(earlier);
            double lastLaunchUT = earlier.PhaseAnchorUT + Math.Floor((fromUT - earlier.PhaseAnchorUT) / step) * step, untilUT = fromUT;
            bool fits = GhostPlaybackLogic.UnitHasUniformCycles(earlier);
            GhostPlaybackLogic.LoopUnit flying = earlier;
            if (fits && fromUT >= earlier.PhaseAnchorUT)
            {
                flying = BehindTheLastShip(earlier, lastLaunchUT, span, out double begunSeconds);
                // A stage may fall on after the flight, until the first launch that is not flown would show.
                untilUT = Math.Max(fromUT, lastLaunchUT + Math.Max(span,
                    Math.Min(earlier.RenderSpanEndUT - earlier.SpanStartUT, begunSeconds + 0.99 * step)));
            }
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' one ship at a time hand-over from={fromUT.ToString("F1", ic)} " +
                    (fits ? "finishes=ships-under-way" : "finishes=never (its launches are no even row, it keeps them)") +
                    $" lastEarlierLaunch={lastLaunchUT.ToString("F1", ic)} until={untilUT.ToString("F1", ic)} " +
                    $"earlierStep={step.ToString("F1", ic)}s span={span.ToString("F1", ic)}s");
            }
            return fits
                ? Build(UnitTiming.From(untilUT, new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, untilUT)), out unit, out memberArray)
                : TryKeepEarlier(out unit, out memberArray);
        }

        /// <summary>
        /// <paramref name="earlier"/> with no launch after the one at <paramref name="lastLaunchUT"/>: it leaves out more and more
        /// of the flight, always just behind its last ship (<see cref="GhostPlaybackLogic.LoopUnit.BeginningLater"/>), until
        /// that one is <paramref name="seconds"/> into it. <paramref name="begunSeconds"/>: what is left out at the end. Pure.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit BehindTheLastShip(
            in GhostPlaybackLogic.LoopUnit earlier, double lastLaunchUT, double seconds, out double begunSeconds)
        {
            double step = earlier.OverlapCadenceSeconds;
            GhostPlaybackLogic.LoopUnit flying = earlier;
            begunSeconds = 0.0;
            while (seconds > begunSeconds + 0.95 * step)
            {
                begunSeconds += 0.9 * step;
                double pastUT = lastLaunchUT + begunSeconds + 0.05 * step;
                flying = earlier.BeginningLater(
                    begunSeconds, new GhostPlaybackLogic.EarlierLoopRun(flying, pastUT, pastUT, keepsItsShips: true));
            }
            return flying;
        }
    }
}
