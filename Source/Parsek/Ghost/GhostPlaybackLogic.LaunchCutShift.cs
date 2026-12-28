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
    // Before the first cut (the climb) the removed time is 0, so the launch stays on its pad. From the
    // sphere-of-influence exit to the arrival at the target nothing is shifted.
    //
    // At the target the same thing happens the other way round (todo REAIM-LANDING-CAPTURE-BURN-STEP):
    // the re-timer (DestinationLoiterTrim) stands the planet right for the landing, after the cut, so it is
    // the samples BEFORE the cut that are off their orbits, by the time still to be cut (ArrivalCutShift).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The body-fixed shift (seconds) of recorded time <paramref name="loopUT"/> on the launch side of
        /// cycle <paramref name="cycle"/> of <paramref name="unit"/>: minus the loiter time cut before it,
        /// plus that cycle's wait in the parking orbit of a launch moon; 0 before either, past
        /// <see cref="LoopUnit.LaunchCutShiftEndUT"/> and on every unit without one; at the target of a landing
        /// that cuts its parking orbit there, plus the time still to be cut, unless the recording at
        /// <paramref name="index"/> is left out of that one (-1: the ship). Pure.
        /// </summary>
        internal static double ResolveLaunchCutShiftSeconds(
            in LoopUnit unit, double loopUT, long cycle, int index = -1)
        {
            LaunchCutClock cut = unit.LaunchCutForCycle(cycle, index);
            return cut != null ? cut.ShiftAt(loopUT) : 0.0;
        }

        /// <summary>The unit's cuts and shift end as one object; null for a NaN end (no shift) without a
        /// shift at the target. Pure.</summary>
        private static LaunchCutClock BuildLaunchCutClock(
            IReadOnlyList<LoopCut> cuts, double shiftEndUT, ArrivalCutShift arrivalCut)
        {
            if (double.IsNaN(shiftEndUT))
                return arrivalCut == null ? null
                    : new LaunchCutClock(new double[0], new double[0], double.NegativeInfinity) { ArrivalCut = arrivalCut };
            int count = cuts != null ? cuts.Count : 0;
            var ends = new double[count];
            var lengths = new double[count];
            for (int i = 0; i < count; i++)
            {
                ends[i] = cuts[i].EndUT;
                lengths[i] = cuts[i].LengthSeconds;
            }
            return new LaunchCutClock(ends, lengths, shiftEndUT) { ArrivalCut = arrivalCut };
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
            private readonly ArrivalCutShift arrivalCut;

            /// <param name="turned">The clocks of the windows that turn and so do not wait, or null.</param>
            internal MoonWaitClocks(
                Parsek.Reaim.MoonLaunchTiming timing, IReadOnlyList<LoopCut> cuts, double launchCutShiftEndUT,
                MoonTurnClocks turned = null, ArrivalCutShift arrivalCut = null)
            {
                this.arrivalCut = arrivalCut;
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
                    { InertialConicBody = timing.LaunchMoon, ArrivalCut = arrivalCut };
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
            private readonly Func<Parsek.Reaim.MoonWindowTurn, LaunchSideTurn> turnOf;
            private readonly LaunchCutClock cut;
            private readonly Func<LaunchCutClock> newClock;
            private readonly Dictionary<long, LaunchCutClock> byCycle = new Dictionary<long, LaunchCutClock>();

            internal MoonTurnClocks(Parsek.Reaim.MoonLaunchTiming timing,
                Func<Parsek.Reaim.MoonWindowTurn, LaunchSideTurn> turnOf,
                IReadOnlyList<LoopCut> cuts, double launchCutShiftEndUT, LaunchCutClock cut,
                ArrivalCutShift arrivalCut = null)
            {
                this.timing = timing;
                this.turnOf = turnOf;
                this.cut = cut;
                newClock = () => BuildLaunchCutClock(cuts, launchCutShiftEndUT, arrivalCut)
                    ?? new LaunchCutClock(new double[0], new double[0], double.NegativeInfinity);
            }

            internal LaunchCutClock ForCycle(long cycle)
            {
                if (byCycle.TryGetValue(cycle, out LaunchCutClock clock) || Parsek.Reaim.ClockAnswersAside.TryGet(this, cycle, out clock))
                    return clock;
                Parsek.Reaim.MoonWindowTurn turn = timing.Turns.For(cycle);
                clock = cut;
                if (turn.TurnDegrees != 0.0)
                {
                    clock = newClock();
                    clock.Turn = turnOf(turn);
                    // From the moon's ground its orbits are handed out turned as far as that ground has.
                    if (timing.Pad != null)
                        clock.InertialConicBody = timing.LaunchMoon;
                }
                if (!Parsek.Reaim.ClockAnswersAside.Keep(this, cycle, clock))
                    byCycle[cycle] = clock;
                return clock;
            }
        }

        /// <summary>
        /// The shift clocks of a re-aimed loop whose windows end in orbit round the target and turn that
        /// orbit (todo REAIM-MAP-LEG-TURN-LEFTOVERS): the launch side's clock with the window's
        /// <see cref="LaunchCutClock.ArrivalTurn"/>, and, on a loop that turns its launch where it stands
        /// (<c>ReaimMissionPlan.DepartureTurnInPlace</c>), its <see cref="LaunchCutClock.Turn"/>. A window that does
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
                if (byCycle.TryGetValue(cycle, out LaunchCutClock clock) || Parsek.Reaim.ClockAnswersAside.TryGet(this, cycle, out clock))
                    return clock;
                LaunchSideTurn turn = cycle >= 0 ? turnOf?.Invoke(cycle) : null;
                LaunchSideTurn launchTurn = cycle >= 0 ? launchTurnOf?.Invoke(cycle) : null;
                if (turn == null && launchTurn == null)
                    return launchSide;
                clock = LaunchCutClock.WithArrivalTurn(launchSide, turn);
                if (launchTurn != null)
                    clock.Turn = launchTurn;
                if (!Parsek.Reaim.ClockAnswersAside.Keep(this, cycle, clock))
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
                    ? unit.LaunchCutAt(liveUT(), index) : unit.LaunchCutOf(index);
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
        /// The bodies whose conics a placement of <paramref name="state"/> leaves as the trajectory hands them
        /// out (<see cref="LoopTurnBack.TurnedConicBodies"/>): a turned later piece's, else the launch moon a
        /// ground launch waits round. None for every other ghost. Pure.
        /// </summary>
        internal static TurnedBodies TurnedConicBodiesOf(GhostPlaybackState state)
            => state.turnedConicBodies.IsNone && state.turnedConicBodies.Tilts == null ? state.launchCut?.InertialConicBody : state.turnedConicBodies;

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
            if (cut != null && !cut.ShiftsNothing)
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

        /// <summary>
        /// The shift of a re-aimed landing's samples before a cut of its parking orbit at the target
        /// (<see cref="ArrivalCutShift"/>), or null (today's look) with <paramref name="reason"/>: no cut there
        /// (<c>no-cut-at-target</c>); a clock that does not stand the planet right for the landing after the
        /// cut (<c>descent-trigger</c>, whose landing is timed on its own, or <c>no-rotation-hold</c>); or
        /// something drawn on this clock, a dropped stage included, in the air or on the ground of the
        /// target or its moons before the last cut ends, or low over it unless it is the target's own and the
        /// recording does not come down there before that (<c>ground-before-cut</c>), which stays on its recorded
        /// ground; or a clock that stands the planet right for a part before that end
        /// (<paramref name="clockSetForUT"/>, NaN when unknown; <c>clock-set-before-cut</c>). A recording that has data then near another body the mission touches is left out
        /// by its index. Pure.
        /// </summary>
        internal static ArrivalCutShift DecideArrivalCutShift(
            IReadOnlyList<LoopCut> cuts, double arrivalUT, string target, bool descentTrigger, bool holdsForTheGround,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, Func<string, string> referenceBodyOf,
            out double removedSeconds, out string reason, double clockSetForUT = double.NaN)
        {
            removedSeconds = 0.0;
            reason = "no-cut-at-target";
            var ends = new List<double>();
            var lengths = new List<double>();
            double lastEnd = double.NegativeInfinity;
            for (int i = 0; cuts != null && i < cuts.Count; i++)
            {
                if (!(cuts[i].StartUT >= arrivalUT) || !(cuts[i].LengthSeconds > 0.0))
                    continue;
                ends.Add(cuts[i].EndUT);
                lengths.Add(cuts[i].LengthSeconds);
                removedSeconds += cuts[i].LengthSeconds;
                lastEnd = Math.Max(lastEnd, cuts[i].EndUT);
            }
            if (ends.Count == 0)
                return null;
            reason = descentTrigger ? "descent-trigger" : !holdsForTheGround ? "no-rotation-hold" : null;
            if (reason != null)
                return null;

            var members = new HashSet<int>(memberIndices ?? Array.Empty<int>());
            var drawn = new List<int>();
            var touched = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; committed != null && i < committed.Count; i++)
            {
                if (committed[i] == null || !(members.Contains(i) || members.Contains(committed[i].LoopSyncParentIdx)))
                    continue;
                drawn.Add(i);
                CollectSurfaceCoupledBodies(committed[i], touched, committed);
            }
            HashSet<int> untouched = null;
            foreach (int i in drawn)
            {
                Recording rec = committed[i];
                // Points no section describes: nothing says they are clear of the ground.
                if ((rec.TrackSections == null || rec.TrackSections.Count == 0) && rec.Points != null
                    && rec.Points.Exists(p => p.ut >= arrivalUT && p.ut < lastEnd))
                    (untouched ?? (untouched = new HashSet<int>())).Add(i);
                for (int s = 0; rec.TrackSections != null && s < rec.TrackSections.Count; s++)
                {
                    TrackSection section = rec.TrackSections[s];
                    if (section.endUT <= arrivalUT || section.startUT >= lastEnd)
                        continue;
                    string body = SectionBody(section);
                    if (body == null)
                        continue; // holds nothing that is drawn
                    bool atTarget = string.Equals(body, target, StringComparison.Ordinal);
                    if (atTarget
                        || string.Equals(referenceBodyOf?.Invoke(body), target, StringComparison.Ordinal))
                    {
                        if (!IsSurfaceCoupledEnvironment(section.environment)
                            || (atTarget && section.environment == SegmentEnvironment.Approach
                                && !ComesDownBy(rec, lastEnd, committed)))
                            continue;
                        reason = "ground-before-cut rec=" + rec.RecordingId + " env=" + section.environment
                            + " at=" + section.startUT.ToString("F0", CultureInfo.InvariantCulture);
                        return null;
                    }
                    if (touched.Contains(body))
                        (untouched ?? (untouched = new HashSet<int>())).Add(i);
                }
            }
            if (clockSetForUT < lastEnd)
            {
                reason = "clock-set-before-cut at=" + clockSetForUT.ToString("F0", CultureInfo.InvariantCulture);
                return null;
            }
            return new ArrivalCutShift(arrivalUT, ends.ToArray(), lengths.ToArray(), untouched);
        }

        // A recording that ends on the ground, crashed or landed, no later than ut. A crash that was
        // only predicted and that a later flight flew past did not happen.
        private static bool ComesDownBy(Recording rec, double ut, IReadOnlyList<Recording> committed)
            => rec.EndUT <= ut && (rec.TerminalStateValue == TerminalState.Destroyed
                    || rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed)
                && !((rec.TerminalPredicted || rec.TerminalStateValue == TerminalState.Destroyed)
                    && LinkedOldTip.Is(rec, committed));

        internal static string SectionBody(in TrackSection section)
            => section.frames != null && section.frames.Count > 0 ? section.frames[0].bodyName
                : section.bodyFixedFrames != null && section.bodyFixedFrames.Count > 0 ? section.bodyFixedFrames[0].bodyName
                : section.checkpoints != null && section.checkpoints.Count > 0 ? section.checkpoints[0].bodyName : null;
    }
}
