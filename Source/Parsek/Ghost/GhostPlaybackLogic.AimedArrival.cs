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
            => unit.RelaunchSchedule == null && unit.ArrivalTurnSource != null
                && Math.Abs(loopUT - (unit.ArrivalHoldAtUT - AimedArrivalStandSeconds)) <= CoastLeadAgreeSeconds;

        /// <summary>
        /// The wait of the active window as a <see cref="LoopInsert"/> that holds the clock, for the map's
        /// bounds (<see cref="TryWidenCoastHoldBounds"/>). False on a unit or window that does not arrive
        /// later.
        /// </summary>
        internal static bool TryGetAimedArrivalHold(in LoopUnit unit, double currentUT, out LoopInsert hold)
        {
            hold = default(LoopInsert);
            if (unit.RelaunchSchedule != null || unit.ArrivalTurnSource == null || double.IsNaN(unit.ArrivalHoldAtUT))
                return false;
            SpanLoopFrame frame = ComputeUnitSpanLoopFrame(unit, currentUT);
            double later = frame.Resolved ? unit.ArrivalTurnSource.ArrivesLaterSeconds(frame.CycleIndex) : 0.0;
            if (!(later > 0.0))
                return false;
            hold.AtUT = unit.ArrivalHoldAtUT - AimedArrivalStandSeconds;
            hold.Seconds = later;
            hold.Holds = true;
            return true;
        }

        /// <summary>How much later than the loop clock's own arrival the leg that ends at
        /// <paramref name="recordedUT"/> gets there in the active window: 0 unless that instant is the unit's
        /// arrival and the window arrives later.</summary>
        internal static double ArrivesLaterSecondsAt(in LoopUnit unit, double currentUT, double recordedUT)
            => Math.Abs(recordedUT - unit.ArrivalHoldAtUT) <= CoastLeadAgreeSeconds
                && TryGetAimedArrivalHold(unit, currentUT, out LoopInsert hold) ? hold.Seconds : 0.0;
    }
}
