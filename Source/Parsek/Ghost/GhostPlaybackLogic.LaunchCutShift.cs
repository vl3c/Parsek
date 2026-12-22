using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launch-side loiter cut's body-fixed shift (todo REAIM-CUT-PARKING-BURN-OFF-ORBIT).
    //
    // A re-aimed loop skips whole revolutions of a long parking orbit (LoopUnit.LoiterCuts). An orbit
    // is inertial, so skipping whole periods is seamless, but the planet has turned that much less at
    // the live clock, and recorded body-fixed samples ride the planet: the departure burn flown after
    // the parking orbit was drawn up to thousands of km off the orbit it leaves. The samples after a
    // cut are derotated by the time the cut removed, through the same per-placement shift the M4b
    // phasing knob uses (GhostPlaybackState.bodyFixedShiftSeconds): at the launch side that knob's own
    // formula, (live - launch) - (loopUT - spanStart), is exactly minus the removed time.
    //
    // Before the first cut (the climb) the removed time is 0, so the launch stays on its pad. Past the
    // sphere-of-influence exit nothing is shifted: destination-side cuts and holds have their own rule.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The body-fixed shift (seconds, at most 0) of recorded time <paramref name="loopUT"/> on the
        /// launch side of <paramref name="unit"/>: minus the loiter time cut before it, 0 before the
        /// first cut, past <see cref="LoopUnit.LaunchCutShiftEndUT"/> and on every unit without one. Pure.
        /// </summary>
        internal static double ResolveLaunchCutShiftSeconds(in LoopUnit unit, double loopUT)
        {
            // The negated comparison also refuses a NaN end (every unit without a launch-side cut).
            if (!(loopUT < unit.LaunchCutShiftEndUT))
                return 0.0;
            IReadOnlyList<LoopCut> cuts = unit.LoiterCuts;
            double removed = 0.0;
            for (int i = 0; cuts != null && i < cuts.Count; i++)
                if (cuts[i].EndUT <= loopUT)
                    removed += cuts[i].LengthSeconds;
            return removed == 0.0 ? 0.0 : -removed;
        }

        /// <summary>
        /// Where the launch-side shift ends for a re-aimed loop: the recorded sphere-of-influence exit,
        /// or NaN (no shift, today's look) with <paramref name="reason"/> when no cut ends before it
        /// (<c>no-launch-cut</c>) or a member touches air or ground between the first cut and the exit
        /// (<c>surface-after-cut</c>: a landing must stay on its recorded ground). Debris is not asked:
        /// a dropped stage moves with the ship that dropped it. Pure.
        /// </summary>
        internal static double DecideLaunchCutShiftEndUT(
            IReadOnlyList<LoopCut> cuts, double soiExitUT, IReadOnlyList<Recording> committed,
            IReadOnlyList<int> memberIndices, out double removedSeconds, out string reason)
        {
            removedSeconds = 0.0;
            reason = "no-launch-cut";
            double firstEnd = double.NaN;
            for (int i = 0; cuts != null && i < cuts.Count; i++)
            {
                if (!(cuts[i].EndUT < soiExitUT) || !(cuts[i].LengthSeconds > 0.0))
                    continue;
                removedSeconds += cuts[i].LengthSeconds;
                if (double.IsNaN(firstEnd) || cuts[i].EndUT < firstEnd)
                    firstEnd = cuts[i].EndUT;
            }
            if (double.IsNaN(firstEnd))
                return double.NaN;

            for (int m = 0; memberIndices != null && m < memberIndices.Count; m++)
            {
                int index = memberIndices[m];
                Recording rec = committed != null && index >= 0 && index < committed.Count ? committed[index] : null;
                if (rec == null || rec.IsDebris || rec.TrackSections == null)
                    continue;
                for (int s = 0; s < rec.TrackSections.Count; s++)
                {
                    TrackSection section = rec.TrackSections[s];
                    if (section.endUT <= firstEnd || section.startUT >= soiExitUT
                        || !(section.environment == SegmentEnvironment.Atmospheric
                            || section.environment == SegmentEnvironment.SurfaceMobile
                            || section.environment == SegmentEnvironment.SurfaceStationary))
                        continue;
                    reason = "surface-after-cut rec=" + rec.RecordingId + " env=" + section.environment
                        + " at=" + section.startUT.ToString("F0", CultureInfo.InvariantCulture);
                    return double.NaN;
                }
            }
            reason = null;
            return soiExitUT;
        }
    }
}
