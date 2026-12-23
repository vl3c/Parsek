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
        /// The body-fixed shift (seconds) of recorded time <paramref name="loopUT"/> on the launch side of
        /// cycle <paramref name="cycle"/> of <paramref name="unit"/>: minus the loiter time cut before it,
        /// plus that cycle's wait in the parking orbit of a launch moon; 0 before either, past
        /// <see cref="LoopUnit.LaunchCutShiftEndUT"/> and on every unit without one. Pure.
        /// </summary>
        internal static double ResolveLaunchCutShiftSeconds(in LoopUnit unit, double loopUT, long cycle)
        {
            LaunchCutClock cut = unit.LaunchCutForCycle(cycle);
            return cut != null ? cut.ShiftAt(loopUT) : 0.0;
        }

        /// <summary>The unit's cuts and shift end as one object; null for a NaN end (no shift). Pure.</summary>
        private static LaunchCutClock BuildLaunchCutClock(IReadOnlyList<LoopCut> cuts, double shiftEndUT)
        {
            if (double.IsNaN(shiftEndUT))
                return null;
            int count = cuts != null ? cuts.Count : 0;
            var ends = new double[count];
            var lengths = new double[count];
            for (int i = 0; i < count; i++)
            {
                ends[i] = cuts[i].EndUT;
                lengths[i] = cuts[i].LengthSeconds;
            }
            return new LaunchCutClock(ends, lengths, shiftEndUT);
        }

        /// <summary>
        /// The shift clocks of a launch from the ground of a turning moon (<c>MoonLaunchTiming.Pad</c>,
        /// todo REAIM-MOON-LAUNCH): the burn out of the parking orbit is flown later after the launch than
        /// recorded by that window's wait, the moon has turned that much more under it, and the recorded
        /// ground-fixed samples are derotated by the wait, a cut of negative length. One clock a number
        /// of revolutions, built when first asked for.
        /// </summary>
        internal sealed class MoonWaitClocks
        {
            private readonly Parsek.Reaim.MoonLaunchTiming timing;
            private readonly IReadOnlyList<LoopCut> cuts;
            private readonly double shiftEndUT;
            private readonly Dictionary<long, LaunchCutClock> byRevolutions = new Dictionary<long, LaunchCutClock>();

            private readonly MoonTurnClocks turned;

            /// <param name="turned">The clocks of the windows that turn and so do not wait, or null.</param>
            internal MoonWaitClocks(
                Parsek.Reaim.MoonLaunchTiming timing, IReadOnlyList<LoopCut> cuts, double launchCutShiftEndUT,
                MoonTurnClocks turned = null)
            {
                this.turned = turned;
                this.timing = timing;
                bool hasCut = !double.IsNaN(launchCutShiftEndUT);
                this.cuts = hasCut ? cuts : null;
                shiftEndUT = hasCut ? launchCutShiftEndUT : timing.Pad.MoonExitUT;
            }

            internal LaunchCutClock ForCycle(long cycle)
            {
                Parsek.Reaim.MoonWindow window = timing.WindowAt(cycle);
                if (turned != null && window.TurnDegrees != 0.0)
                    return turned.ForCycle(cycle);
                if (byRevolutions.TryGetValue(window.WaitRevolutions, out LaunchCutClock clock))
                    return clock;
                int count = cuts != null ? cuts.Count : 0;
                var ends = new double[count + 1];
                var lengths = new double[count + 1];
                for (int i = 0; i < count; i++)
                {
                    ends[i] = cuts[i].EndUT;
                    lengths[i] = cuts[i].LengthSeconds;
                }
                ends[count] = timing.Pad.ParkEndUT;
                lengths[count] = -window.WaitSeconds;
                clock = new LaunchCutClock(ends, lengths, shiftEndUT)
                    { InertialConicBody = timing.LaunchMoon };
                byRevolutions[window.WaitRevolutions] = clock;
                return clock;
            }
        }

        /// <summary>
        /// The shift clocks of a moon launch whose windows turn (<c>MoonLaunchTiming.Turns</c>): the unit's
        /// own loiter cuts with each window's <see cref="LaunchSideTurn"/>, built when first asked for.
        /// </summary>
        internal sealed class MoonTurnClocks
        {
            private readonly Parsek.Reaim.MoonLaunchTiming timing;
            private readonly Func<double, LaunchSideTurn> turnOf;
            private readonly LaunchCutClock cut;
            private readonly Func<LaunchCutClock> newClock;
            private readonly Dictionary<long, LaunchCutClock> byCycle = new Dictionary<long, LaunchCutClock>();

            internal MoonTurnClocks(Parsek.Reaim.MoonLaunchTiming timing, Func<double, LaunchSideTurn> turnOf,
                IReadOnlyList<LoopCut> cuts, double launchCutShiftEndUT, LaunchCutClock cut)
            {
                this.timing = timing;
                this.turnOf = turnOf;
                this.cut = cut;
                newClock = () => BuildLaunchCutClock(cuts, launchCutShiftEndUT)
                    ?? new LaunchCutClock(new double[0], new double[0], double.NegativeInfinity);
            }

            internal LaunchCutClock ForCycle(long cycle)
            {
                if (byCycle.TryGetValue(cycle, out LaunchCutClock clock))
                    return clock;
                double degrees = timing.WindowAt(cycle).TurnDegrees;
                clock = cut;
                if (degrees != 0.0)
                {
                    clock = newClock();
                    clock.Turn = turnOf(degrees);
                    // From the moon's ground its orbits are handed out turned as far as that ground has.
                    if (timing.Pad != null)
                        clock.InertialConicBody = timing.LaunchMoon;
                }
                byCycle[cycle] = clock;
                return clock;
            }
        }

        /// <summary>
        /// The shift clocks of a re-aimed loop whose windows end in orbit round the target and turn that
        /// orbit (todo REAIM-MAP-LEG-TURN-LEFTOVERS): the launch side's clock with the window's
        /// <see cref="LaunchCutClock.ArrivalTurn"/>, and, on a loop that turns its launch where it stands
        /// (<c>KeptFirstLeg.TurnsInPlace</c>), its <see cref="LaunchCutClock.Turn"/>. A window that does
        /// not turn keeps the launch side's own clock, and is asked again each time: only a turned answer is
        /// kept.
        /// </summary>
        internal sealed class ArrivalTurnClocks
        {
            private readonly Func<long, LaunchSideTurn> turnOf, launchTurnOf;
            private readonly Dictionary<long, LaunchCutClock> byCycle = new Dictionary<long, LaunchCutClock>();

            internal ArrivalTurnClocks(Func<long, LaunchSideTurn> turnOf, Func<long, LaunchSideTurn> launchTurnOf = null)
            {
                this.turnOf = turnOf;
                this.launchTurnOf = launchTurnOf;
            }

            internal LaunchCutClock ForCycle(long cycle, LaunchCutClock launchSide)
            {
                if (byCycle.TryGetValue(cycle, out LaunchCutClock clock))
                    return clock;
                LaunchSideTurn turn = cycle >= 0 ? turnOf?.Invoke(cycle) : null;
                LaunchSideTurn launchTurn = cycle >= 0 ? launchTurnOf?.Invoke(cycle) : null;
                if (turn == null && launchTurn == null)
                    return launchSide;
                clock = LaunchCutClock.WithArrivalTurn(launchSide, turn);
                if (launchTurn != null)
                    clock.Turn = launchTurn;
                byCycle[cycle] = clock;
                return clock;
            }
        }

        /// <summary>
        /// The launch cut committed index <paramref name="index"/> is drawn with when it has no ghost
        /// state to ask: its own loop unit's, or its parent's for a loop-synced dropped stage
        /// (<paramref name="loopSyncParentIdx"/>), as the engine stamps them. Null when it is drawn by
        /// no loop unit that carries one. <paramref name="liveUT"/> picks the launch on a unit whose wait
        /// at its launch moon differs from launch to launch, and is asked only there; null reads the cuts
        /// alone. Pure.
        /// </summary>
        internal static LaunchCutClock ResolveLaunchCutOf(
            int index, int loopSyncParentIdx, LoopUnitSet units, Func<double> liveUT)
        {
            if (units == null)
                return null;
            if (units.TryGetUnitForMember(index, out LoopUnit unit)
                || (loopSyncParentIdx >= 0 && units.TryGetUnitForMember(loopSyncParentIdx, out unit)))
                return liveUT != null && unit.LaunchCutVariesByCycle
                    ? unit.LaunchCutAt(liveUT()) : unit.LaunchCut;
            return null;
        }

        /// <summary>
        /// The launch cut's shift (seconds) of the map marker of one launch of loop member
        /// <paramref name="index"/> at its own head <paramref name="headUT"/>: the early second ghost
        /// of a re-aimed loop, which the engine draws with the same shift. 0 for every other copy. A moon launch never has a
        /// second copy, so its wait is not asked for. Pure.
        /// </summary>
        internal static double ResolveCopyMarkerShiftSeconds(int index, double headUT, LoopUnitSet units)
            => ResolveLaunchCutOf(index, -1, units, null)?.ShiftAt(headUT) ?? 0.0;

        /// <summary>
        /// The body whose conics a placement of <paramref name="state"/> leaves as the trajectory hands them
        /// out (<see cref="LoopTurnBack.TurnedConicBody"/>): a turned later piece's, else the launch moon a
        /// ground launch waits round. Null for every other ghost. Pure.
        /// </summary>
        internal static string TurnedConicBodyOf(GhostPlaybackState state)
            => state.turnedConicBody ?? state.launchCut?.InertialConicBody;

        /// <summary>
        /// The knob shift (seconds) a position read of <paramref name="state"/> at recorded time
        /// <paramref name="playbackUT"/> takes, so it answers where the ghost is drawn: the launch cut's
        /// shift of that time when the engine stamped one, else the shift it stamped for the frame. A
        /// null state has no stamp, so its caller names the cut (<see cref="ResolveLaunchCutOf"/>) or
        /// reads the recorded place. Pure.
        /// </summary>
        internal static double ResolveReadKnobShiftSeconds(
            GhostPlaybackState state, LaunchCutClock unstampedCut, double playbackUT)
        {
            LaunchCutClock cut = state != null ? state.launchCut : unstampedCut;
            if (cut != null)
                return cut.ShiftAt(playbackUT);
            return state != null ? state.bodyFixedShiftSeconds : 0.0;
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
