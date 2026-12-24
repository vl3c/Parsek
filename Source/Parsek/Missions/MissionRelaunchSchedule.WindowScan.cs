using System.Collections.Generic;

namespace Parsek
{
    // The look-ahead search of MissionRelaunchSchedule, carried from one launch to the next (loop
    // solver weakness W11, todo LOOP-SCHEDULE-STOPS-AT-8192).
    //
    // MissionPeriodicity.TryFindNextScheduleK answers one launch: the first k in
    // [kStart, kStart + lookahead) where every constraint is within its tolerance, else the k
    // with the smallest worst residual there. Walking a schedule asks that question once per
    // launch, with windows that overlap almost whole. Where no window holds an aligned k (the
    // Jool moons after about 40 years) each launch scanned the same 4096 steps again: 16 million
    // steps to reach year 100, 87 million to reach year 500, in one frame at every rebuild.
    //
    // This keeps the scored steps instead: every k is scored once, and the best of the current
    // window is the front of a list whose residuals only grow toward the back. The answers are
    // the scan's own, bit for bit, because each step IS a one-step call of that scan
    // (ScheduleWindowScanTests walks both side by side).
    internal sealed partial class MissionRelaunchSchedule
    {
        private struct ScoredStep
        {
            public long K;
            public long ShiftRevs;
            public double Residual;
        }

        // The window minimum: k and residual both increase from windowBestHead to the end, so the
        // front is the smallest residual of the scored window (the earliest k on a tie).
        private readonly List<ScoredStep> windowBest = new List<ScoredStep>();
        private int windowBestHead;
        private long scoredFromK = long.MaxValue; // no aligned k in [scoredFromK, scoredEndK)
        private long scoredEndK = long.MinValue;

        /// <summary>How many anchor steps this schedule has scored (diagnostic, and the work half
        /// of the safety cap).</summary>
        internal long ScoredStepCount { get; private set; }

        // TryFindNextScheduleK over [kStart, kStart + lookaheadMultiples) for this schedule's own
        // constraint groups, knob and station lock. kStart never goes back during a walk; a call
        // that does go back (or jumps past the scored steps) starts scoring afresh.
        private bool TryFindInWindow(
            long kStart, out long k, out long shiftRevs, out double resid, out bool within)
        {
            if (kStart < scoredFromK || kStart > scoredEndK)
            {
                windowBest.Clear();
                windowBestHead = 0;
                scoredEndK = kStart;
            }
            scoredFromK = kStart;
            while (windowBestHead < windowBest.Count && windowBest[windowBestHead].K < kStart)
                windowBestHead++;
            if (windowBestHead == windowBest.Count)
            {
                windowBest.Clear();
                windowBestHead = 0;
            }
            else if (windowBestHead >= 1024)
            {
                windowBest.RemoveRange(0, windowBestHead);
                windowBestHead = 0;
            }

            long end = kStart + lookaheadMultiples;
            while (scoredEndK < end)
            {
                long at = scoredEndK++;
                if (!TryScoreStep(at, out shiftRevs, out resid, out within))
                    continue; // the locked station is out of its tolerance there
                if (within)
                {
                    k = at;
                    // The next search starts past this launch, so nothing before it is asked again.
                    windowBest.Clear();
                    windowBestHead = 0;
                    scoredFromK = scoredEndK;
                    return true;
                }
                while (windowBest.Count > windowBestHead
                    && windowBest[windowBest.Count - 1].Residual > resid)
                    windowBest.RemoveAt(windowBest.Count - 1);
                windowBest.Add(new ScoredStep { K = at, ShiftRevs = shiftRevs, Residual = resid });
            }

            within = false;
            if (windowBestHead >= windowBest.Count)
            {
                k = -1;
                shiftRevs = 0;
                resid = double.NaN;
                return false;
            }
            ScoredStep best = windowBest[windowBestHead];
            k = best.K;
            shiftRevs = best.ShiftRevs;
            resid = best.Residual;
            return true;
        }

        // One anchor step scored by the shared scan itself. False when the schedule has a locked
        // station that is out of its tolerance at k.
        private bool TryScoreStep(long k, out long shiftRevs, out double resid, out bool within)
        {
            ScoredStepCount++;
            int stationOtherIndex = stationLock != null
                && stationLock.StationGroup == StationScheduleGroup.Other ? stationLock.StationIndex : -1;
            int stationShiftIndex = stationLock != null
                && stationLock.StationGroup == StationScheduleGroup.Shift ? stationLock.StationIndex : -1;
            return MissionPeriodicity.TryFindNextScheduleK(
                anchorPeriod, otherPeriods, otherTolerances,
                knob?.ShiftPeriods, knob?.ShiftTolerances,
                knob != null ? knob.PeriodSeconds : 0.0,
                knob != null ? knob.ShiftMin : 0,
                knob != null ? knob.ShiftMax : 0,
                k, 1,
                out _, out shiftRevs, out resid, out within,
                stationLock?.OtherBiases, knob != null ? stationLock?.ShiftBiases : null,
                stationOtherIndex, stationShiftIndex, knob?.Landing);
        }
    }
}
