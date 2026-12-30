using System;

namespace Parsek
{
    // The clock of a flight that docks with a real station round another planet and then flies on to a moon there
    // (docs/dev/route-and-loop-rules.md section 9). The arrival is timed to the station, which leaves the moon anywhere on
    // its way round, so the ship stays docked and the clock stands a second time until the moon is where the way on leads.
    // A flight that docks with stations round several moons waits so at each of them until the next one is in place
    // (section 11, MoonsArrivalAim.DockedWaits.cs).
    // Such a wait lies wholly on top of the unit's own clock: up to it nothing changes, and from it on the clock
    // answers as it did that much earlier. The build only gives a unit one whose every launch has the room for it
    // (OrbitArrivalTurn.RoomToWaitSeconds), so no next launch, launch advance or tail ever meets it. Pure.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>A wait docked at a station of a unit's launches, after the one of their arrival
        /// (<see cref="ArrivalTurnSource.SecondWait"/>).</summary>
        internal sealed class SecondWaitAtTarget
        {
            /// <summary>The number of the dock at that next station (<see cref="LoopStationApproachPlan.LaterDock"/>): the one
            /// after the dock where the ship waits.</summary>
            internal const int NextStationDock = 2;

            private readonly Func<long, double> secondsForWindow;
            private readonly Func<long, bool> missesTheNextStation;
            private readonly double readShare;

            // readShare: how fast the pair's orbit is read while the clock stands (LowOrbitWait.ReadShare).
            internal SecondWaitAtTarget(
                double leaveUT, string shipId, OrbitSegment? stayOrbit, double readShare, Func<long, double> secondsForWindow,
                Func<long, bool> missesTheNextStation = null, SecondWaitAtTarget next = null)
            {
                Next = next;
                this.missesTheNextStation = missesTheNextStation;
                this.readShare = readShare;
                StandUT = leaveUT - AimedArrivalStandSeconds;
                ShipId = shipId;
                StayOrbit = stayOrbit;
                this.secondsForWindow = secondsForWindow;
            }

            /// <summary>The wait at a later station of the flight; null for none.</summary>
            internal SecondWaitAtTarget Next { get; }

            /// <summary>How long launch <paramref name="window"/> waits docked over all its stations.</summary>
            internal double AllSeconds(long window)
            {
                double seconds = 0.0;
                for (SecondWaitAtTarget wait = this; wait != null; wait = wait.Next)
                    seconds += wait.Seconds(window);
                return seconds;
            }

            /// <summary>The one of these waits the clock stands for at <paramref name="loopUT"/>; null for none. Pure.</summary>
            internal SecondWaitAtTarget StandingAt(double loopUT)
            {
                SecondWaitAtTarget wait = this;
                while (wait != null && !(Math.Abs(loopUT - wait.StandUT) <= CoastLeadAgreeSeconds))
                    wait = wait.Next;
                return wait;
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

            /// <summary>Launch <paramref name="window"/> waits for the moon alone, where the ship's next station is not in place
            /// then: it is flown there as recorded. False where no station is waited for.</summary>
            internal bool MissesTheNextStation(long window) => missesTheNextStation != null && missesTheNextStation(window);

            /// <summary>How far ahead the pair's orbit is read when the clock has stood for <paramref name="stood"/> seconds
            /// of a wait of <paramref name="seconds"/>. The second up to the instant the ship leaves was flown at the
            /// wait's start, at the orbit's own speed. Pure.</summary>
            internal double LeadAfter(double stood, double seconds)
                => stood * (OrbitSeconds(seconds) + AimedArrivalStandSeconds) / (seconds + AimedArrivalStandSeconds);

            /// <summary>What a wait of <paramref name="seconds"/> moves the pair on along its orbit, in seconds of
            /// that orbit. Pure.</summary>
            internal double OrbitSeconds(double seconds) => seconds * readShare;

            /// <summary>True for the docked pair on the orbit put in the place of its samples, at any of the stations. Pure.</summary>
            internal bool PutsOnTheStayOrbit(IPlaybackTrajectory traj, double ut)
                => (StayOrbit is OrbitSegment stay && traj != null && traj.RecordingId == ShipId
                    && ut >= stay.startUT && ut <= stay.endUT) || Next?.PutsOnTheStayOrbit(traj, ut) == true;
        }

        /// <summary>When launch <paramref name="launch"/> of a unit that lists none has played
        /// <paramref name="playedSeconds"/> of its span (cuts taken out), its arrival wait behind it.</summary>
        internal static double LiveUTAfterArrivalHold(in LoopUnit unit, long launch, double playedSeconds)
        {
            if (unit.PathClock != null)
                return unit.PathClock.LiveUTAtTarget(launch, playedSeconds);
            double cadence = UnitLaunchCadenceSeconds(unit);
            ResolveSpanLoopHoldsAndSlack(
                unit.SpanEndUT - unit.SpanStartUT, cadence, launch, unit.PhaseAnchorUT, unit.SpanStartUT, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, out double playedSpan, out double hold,
                unit.ArrivalTurnSource, unit.MoonLaunch);
            return unit.PhaseAnchorForCycle(launch) + launch * cadence + Math.Min(playedSeconds, playedSpan) + hold;
        }

        // The unit's own frame at `ut`, moved by the docked waits of its launch.
        private static SpanLoopFrame WithSecondWait(in LoopUnit unit, double ut, in SpanLoopFrame frame)
        {
            double behind = 0.0;
            for (SecondWaitAtTarget wait = frame.Resolved ? unit.ArrivalTurnSource?.SecondWait : null; wait != null; wait = wait.Next)
            {
                double seconds = wait.Seconds(frame.CycleIndex);
                if (!(seconds > 0.0))
                    continue;
                double stood = ut - behind - LiveUTAfterArrivalHold(
                    unit, frame.CycleIndex, CompressSpanUT(wait.StandUT, unit.LoiterCuts) - unit.SpanStartUT);
                if (!(stood > 0.0))
                    break;
                if (stood <= seconds + AimedArrivalStandSeconds)
                    return new SpanLoopFrame(true, wait.StandUT, frame.CycleIndex, false,
                        frame.HasSecondary, frame.SecondaryLoopUT, frame.SecondaryCycleIndex, wait.LeadAfter(stood, seconds));
                behind += seconds;
            }
            if (behind == 0.0)
                return frame;
            SpanLoopFrame earlier = ComputeUnitLoopFrameWithoutSecondWait(unit, ut - behind);
            return new SpanLoopFrame(earlier.Resolved, earlier.LoopUT, frame.CycleIndex, earlier.IsInInterCycleTail,
                frame.HasSecondary, frame.SecondaryLoopUT, frame.SecondaryCycleIndex, earlier.CoastLeadSeconds);
        }

        /// <summary>True when <paramref name="loopUT"/> is the instant the unit's clock stands at for a docked wait.</summary>
        internal static bool StandsForSecondWait(in LoopUnit unit, double loopUT)
            => unit.ArrivalTurnSource?.SecondWait?.StandingAt(loopUT) != null;

        /// <summary>The wait docked in <paramref name="orbit"/>, of the ship recorded in <paramref name="recordingId"/>, of the
        /// launch active at <paramref name="currentUT"/> as a hold of the clock, for the map's bounds; false for a launch
        /// without one.</summary>
        internal static bool TryGetSecondWait(in LoopUnit unit, double currentUT, in OrbitSegment orbit, string recordingId, out LoopInsert hold)
        {
            hold = default(LoopInsert);
            SecondWaitAtTarget wait = recordingId == null ? null : unit.ArrivalTurnSource?.SecondWait;
            while (wait != null && !(recordingId == wait.ShipId && wait.StandUT >= orbit.startUT && wait.StandUT <= orbit.endUT))
                wait = wait.Next;
            if (wait == null)
                return false;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            hold.AtUT = wait.StandUT;
            // The map's clock runs on by the lead, so its bounds are the orbit's.
            hold.Seconds = frame.Resolved ? wait.OrbitSeconds(wait.Seconds(frame.CycleIndex)) : 0.0;
            hold.Holds = true;
            return hold.Seconds > 0.0;
        }

        /// <summary>True when the launch active at <paramref name="currentUT"/> waits docked anywhere at the target.</summary>
        internal static bool HasSecondWait(in LoopUnit unit, double currentUT)
            => unit.ArrivalTurnSource?.SecondWait is SecondWaitAtTarget wait
                && ComputeUnitLoopFrame(unit, currentUT) is SpanLoopFrame frame && frame.Resolved && wait.AllSeconds(frame.CycleIndex) > 0.0;
    }
}
