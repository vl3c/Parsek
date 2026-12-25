using System;

namespace Parsek
{
    // The clock of a flight that docks with a real station round another planet and then flies on to a moon there
    // (docs/dev/route-and-loop-rules.md section 9). The arrival is timed to the station, which leaves the moon anywhere on
    // its way round, so the ship stays docked and the clock stands a second time until the moon is where the way on leads.
    // The second wait lies wholly on top of the unit's own clock: up to it nothing changes, and from it on the clock
    // answers as it did that much earlier. The build only gives a unit one whose every launch has the room for it
    // (OrbitArrivalTurn.RoomToWaitSeconds), so no next launch, launch advance or tail ever meets it. Pure.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>The second wait of a unit's launches (<see cref="ArrivalTurnSource.SecondWait"/>).</summary>
        internal sealed class SecondWaitAtTarget
        {
            private readonly Func<long, double> secondsForWindow;

            internal SecondWaitAtTarget(double leaveUT, string shipId, OrbitSegment? stayOrbit, Func<long, double> secondsForWindow)
            {
                StandUT = leaveUT - AimedArrivalStandSeconds;
                ShipId = shipId;
                StayOrbit = stayOrbit;
                this.secondsForWindow = secondsForWindow;
            }

            /// <summary>The recorded instant the clock stands at.</summary>
            internal double StandUT { get; }

            /// <summary>The recording of the docked pair then: it goes on round the planet.</summary>
            internal string ShipId { get; }

            /// <summary>The orbit of a stay recorded in samples alone, which stand over the ground
            /// (<see cref="Parsek.Reaim.ClimbStayOrbit"/>); null for one that has its own.</summary>
            internal OrbitSegment? StayOrbit { get; }

            /// <summary>How long launch <paramref name="window"/> waits; 0 for one that is not re-aimed.</summary>
            internal double Seconds(long window)
            {
                double seconds = ArrivalTurnSource.Answer(secondsForWindow, window);
                return seconds > 0.0 ? seconds : 0.0;
            }

            /// <summary>True for the docked pair on the orbit put in the place of its samples. Pure.</summary>
            internal bool PutsOnTheStayOrbit(IPlaybackTrajectory traj, double ut)
                => StayOrbit is OrbitSegment stay && traj != null && traj.RecordingId == ShipId
                    && ut >= stay.startUT && ut <= stay.endUT;
        }

        /// <summary>When launch <paramref name="launch"/> of an evenly stepped or moon-timed unit has played
        /// <paramref name="playedSeconds"/> of its span (cuts taken out), its arrival wait behind it.</summary>
        internal static double LiveUTAfterArrivalHold(in LoopUnit unit, long launch, double playedSeconds)
        {
            double cadence = UnitLaunchCadenceSeconds(unit);
            ResolveSpanLoopHoldsAndSlack(
                unit.SpanEndUT - unit.SpanStartUT, cadence, launch, unit.PhaseAnchorUT, unit.SpanStartUT, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, out double playedSpan, out double hold,
                unit.ArrivalTurnSource, unit.MoonLaunch);
            return unit.PhaseAnchorForCycle(launch) + launch * cadence + Math.Min(playedSeconds, playedSpan) + hold;
        }

        // The unit's own frame at `ut`, moved by the second wait of its launch.
        private static SpanLoopFrame WithSecondWait(in LoopUnit unit, double ut, in SpanLoopFrame frame)
        {
            SecondWaitAtTarget wait = unit.ArrivalTurnSource?.SecondWait;
            double seconds = wait == null || !frame.Resolved ? 0.0 : wait.Seconds(frame.CycleIndex);
            if (!(seconds > 0.0))
                return frame;
            double lead = ut - LiveUTAfterArrivalHold(
                unit, frame.CycleIndex, CompressSpanUT(wait.StandUT, unit.LoiterCuts) - unit.SpanStartUT);
            if (!(lead > 0.0))
                return frame;
            // Up to the instant the ship leaves: the second between was flown at the wait's start.
            if (lead <= seconds + AimedArrivalStandSeconds)
                return new SpanLoopFrame(true, wait.StandUT, frame.CycleIndex, false,
                    frame.HasSecondary, frame.SecondaryLoopUT, frame.SecondaryCycleIndex, lead);
            SpanLoopFrame earlier = ComputeUnitLoopFrameWithoutSecondWait(unit, ut - seconds);
            return new SpanLoopFrame(earlier.Resolved, earlier.LoopUT, frame.CycleIndex, earlier.IsInInterCycleTail,
                frame.HasSecondary, frame.SecondaryLoopUT, frame.SecondaryCycleIndex, earlier.CoastLeadSeconds);
        }

        /// <summary>True when <paramref name="loopUT"/> is the instant the unit's clock stands at a second time.</summary>
        internal static bool StandsForSecondWait(in LoopUnit unit, double loopUT)
            => unit.ArrivalTurnSource?.SecondWait is SecondWaitAtTarget wait
                && Math.Abs(loopUT - wait.StandUT) <= CoastLeadAgreeSeconds;

        /// <summary>The second wait of the launch active at <paramref name="currentUT"/> as a hold of the clock, for the
        /// map's bounds; false for a launch without one.</summary>
        internal static bool TryGetSecondWait(in LoopUnit unit, double currentUT, out LoopInsert hold)
        {
            hold = default(LoopInsert);
            SecondWaitAtTarget wait = unit.ArrivalTurnSource?.SecondWait;
            if (wait == null)
                return false;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            hold.AtUT = wait.StandUT;
            hold.Seconds = frame.Resolved ? wait.Seconds(frame.CycleIndex) : 0.0;
            hold.Holds = true;
            return hold.Seconds > 0.0;
        }
    }
}
