using System;

namespace Parsek
{
    // The clock of a looped landing whose path round the Sun arrives when its landing place has come round
    // (LandingAim, LandingWay.ArrivesLater). The landing keeps the clock it has with a wait at the edge of the
    // target's space: the loop time still stands for the per-window hold, but it stands on the last second of
    // the Sun leg, and the ship flies that leg on meanwhile (SpanLoopFrame.CoastLeadSeconds), so it reaches the
    // edge as the hold ends. Pure.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>How long before the recorded arrival the loop time stands: enough to be on the Sun leg
        /// after any rounding of the loop clock, since legs are half-open.</summary>
        internal const double AimedArrivalStandSeconds = 1.0;

        /// <summary>
        /// The frame's loop time and coast lead at <paramref name="phase"/> (compressed-span phase with only
        /// the arrival hold still in it) when window <paramref name="window"/> arrives later. False, both
        /// untouched, outside the hold and on every window that does not.
        /// </summary>
        internal static bool TryFlyThroughArrivalHold(
            double phase, double holdPhasePos, double holdSeconds, double arrivalHoldAtUT,
            ArrivalTurnSource source, long window, ref double loopUT, ref double coastLeadSeconds)
        {
            double standPos = holdPhasePos - AimedArrivalStandSeconds;
            if (!(holdSeconds > 0.0) || !(standPos > 0.0)
                || !(phase > standPos) || !(phase <= holdPhasePos + holdSeconds)
                || source == null || !(source.ArrivesLaterSeconds(window) > 0.0))
                return false;
            loopUT = arrivalHoldAtUT - AimedArrivalStandSeconds;
            coastLeadSeconds = phase - standPos;
            return true;
        }

        /// <summary>True when <paramref name="loopUT"/> is the instant the unit's clock stands at while the
        /// ship of a later arrival flies on. Only the ship that arrives does: a stage left on an orbit of its
        /// own round the Sun waits there, as it does beside a ship that waits at the edge. The ship's path is the
        /// window's own, closed by the resolver's check; the recorded one, which the map asks with, may be open.</summary>
        internal static bool StandsForAimedArrival(in LoopUnit unit, double loopUT)
            => (unit.ArrivalTurnSource != null || unit.PathClock != null) && !unit.Launches.IsListed
                && (Math.Abs(loopUT - (unit.AimedArrivalUT - AimedArrivalStandSeconds)) <= CoastLeadAgreeSeconds
                    || Math.Abs(loopUT - (unit.OrbitWaitUT - AimedArrivalStandSeconds)) <= CoastLeadAgreeSeconds);

        /// <summary>
        /// The wait of the active window as a <see cref="LoopInsert"/> that holds the clock, for the map's
        /// bounds (<see cref="TryWidenCoastHoldBounds"/>). False on a unit or window that does not arrive
        /// later.
        /// </summary>
        internal static bool TryGetAimedArrivalHold(in LoopUnit unit, double currentUT, out LoopInsert hold)
            => TryGetHoldFlownOnTo(unit, currentUT, unit.AimedArrivalUT, out hold);

        /// <summary>The same for the wait whose ship flies on to <paramref name="recordedUT"/>: the unit's arrival,
        /// or <see cref="LoopUnit.OrbitWaitUT"/>.</summary>
        internal static bool TryGetHoldFlownOnTo(
            in LoopUnit unit, double currentUT, double recordedUT, out LoopInsert hold)
        {
            hold = default(LoopInsert);
            double later = ArrivesLaterSecondsAt(unit, currentUT, recordedUT);
            if (!(later > 0.0))
                return false;
            hold.AtUT = recordedUT - AimedArrivalStandSeconds;
            hold.Seconds = later;
            hold.Holds = true;
            return true;
        }

        // How much later than the loop time's own arrival the active launch is at its target; negative on a
        // path of its own that is shorter than the recorded one.
        private static double ArrivesLaterSecondsNow(in LoopUnit unit, double currentUT)
        {
            if ((unit.ArrivalTurnSource == null && unit.PathClock == null) || unit.Launches.IsListed
                || double.IsNaN(unit.AimedArrivalUT))
                return 0.0;
            if (unit.PathClock != null)
                return unit.PathClock.TryGetActive(currentUT, out long launch)
                    ? unit.PathClock.ArrivesLaterSeconds(launch) : 0.0;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            return frame.Resolved ? unit.ArrivalTurnSource.ArrivesLaterSeconds(frame.CycleIndex) : 0.0;
        }

        /// <summary>How much later than the loop clock's own arrival the leg that ends at
        /// <paramref name="recordedUT"/> gets there in the active window (negative: earlier): 0 unless that
        /// instant is the unit's arrival and the window arrives at another time, or the one the ship leaves an
        /// orbit round the target at after its wait there.</summary>
        internal static double ArrivesLaterSecondsAt(in LoopUnit unit, double currentUT, double recordedUT)
            => Math.Abs(recordedUT - unit.AimedArrivalUT) <= CoastLeadAgreeSeconds
                ? ArrivesLaterSecondsNow(unit, currentUT)
                : Math.Abs(recordedUT - unit.OrbitWaitUT) <= CoastLeadAgreeSeconds
                    && unit.PathClock.TryGetActive(currentUT, out long launch)
                ? unit.PathClock.OrbitWaitSeconds(launch) : 0.0;
    }
}
