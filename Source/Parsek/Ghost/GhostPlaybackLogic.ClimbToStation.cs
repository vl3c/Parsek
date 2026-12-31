using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // How a loop is drawn that goes up from the ground to a station, waits docked there and then flies on to
    // another planet (Reaim.ClimbToStation). Two shifts of time make one launch: everything recorded before the
    // undock is flown at the launch's own, everything after it at the undock's, later or earlier by the docked wait.
    // The ground carries the climb, so its samples ride it and its orbits are handed out turned as far
    // (ReaimMissionPlan.ClimbPieces). What follows the undock turns with the transfer.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The body-fixed shift clocks of such a loop: the unit's own cuts, and from the wait on the shift that puts a
        /// sample at the launch planet back to its recorded place in space, whatever the ground has turned, with the turn
        /// of the departure's orbits. Built when first asked for.
        /// </summary>
        internal sealed class ClimbClocks
        {
            private readonly Parsek.Reaim.MoonLaunchTiming timing;
            private readonly Func<Parsek.Reaim.MoonWindowTurn, LaunchSideTurn> turnOf;
            private readonly IReadOnlyList<LoopCut> cuts;
            private readonly double shiftEndUT, cutBeforeTheWait;
            private readonly ArrivalCutShift arrivalCut;
            private readonly Dictionary<long, LaunchCutClock> byCycle = new Dictionary<long, LaunchCutClock>();

            internal ClimbClocks(Parsek.Reaim.MoonLaunchTiming timing,
                Func<Parsek.Reaim.MoonWindowTurn, LaunchSideTurn> turnOf, IReadOnlyList<LoopCut> cuts, double shiftEndUT,
                ArrivalCutShift arrivalCut)
            {
                this.turnOf = turnOf;
                this.timing = timing;
                this.cuts = cuts ?? new LoopCut[0];
                // Landed, the ship is carried by the ground through whatever is left out of its stay.
                if (timing.Climb.WaitsOnTheGround)
                    this.cuts = this.cuts.Where(c => c.EndUT > timing.Climb.HoldUT).ToList();
                this.shiftEndUT = shiftEndUT;
                this.arrivalCut = arrivalCut;
                cutBeforeTheWait = timing.Climb.HoldUT - CompressSpanUT(timing.Climb.HoldUT, cuts);
            }

            internal LaunchCutClock ForCycle(long cycle)
            {
                if (byCycle.TryGetValue(cycle, out LaunchCutClock clock) || Parsek.Reaim.ClockAnswersAside.TryGet(this, cycle, out clock))
                    return clock;
                // With a moon nothing of it stands on a ground: it is all drawn at its recorded place in space, turned.
                bool onTheGround = timing.Climb.WaitsOnTheGround, inSpace = timing.Climb.Moon != null;
                int count = cuts.Count;
                var ends = new double[count + 1];
                var lengths = new double[count + 1];
                for (int i = 0; i < count; i++)
                {
                    ends[i] = cuts[i].EndUT;
                    lengths[i] = cuts[i].LengthSeconds;
                }
                ends[count] = timing.Climb.HoldUT;
                lengths[count] = onTheGround || inSpace ? 0.0 : -(cutBeforeTheWait + timing.UndockShiftSeconds(cycle) % timing.Climb.DaySeconds);
                LaunchSideTurn turn = turnOf(timing.Turns.For(cycle));
                clock = new LaunchCutClock(ends, lengths, shiftEndUT)
                {
                    ArrivalCut = arrivalCut,
                    FirstLegTurn = FirstLegTurnOf(timing.Climb, timing.UndockShiftSeconds(cycle)),
                    Turn = onTheGround || inSpace ? turn.FromTheLiftoff(timing.Climb.HoldUT) : turn.FromTheWait(timing.Climb.HoldUT),
                    // From the moon's ground its orbits are handed out turned as far as that ground has.
                    InertialConicBody = timing.Pad != null ? timing.LaunchMoon : null,
                };
                if (!Parsek.Reaim.ClockAnswersAside.Keep(this, cycle, clock))
                    byCycle[cycle] = clock;
                return clock;
            }
        }

        // The turn of the samples flown before the wait on a way up that goes with a moon: nothing of it stands on a ground.
        // Null where the ground carries them.
        private static LaunchSideTurn FirstLegTurnOf(Parsek.Reaim.ClimbToStation climb, double undockShiftSeconds)
        {
            Parsek.Reaim.MoonCarriedTurn with = climb.Carried;
            if (climb.IsAimed)
                return climb.WayOf(undockShiftSeconds) is Parsek.Reaim.AimedMoonExit way
                    ? LaunchSideTurn.OfPiece(way.WholeTurnOn(with.Planet.BodyName).Value, double.NegativeInfinity, climb.HoldUT, with.Planet.BodyName,
                        (body, ut) => TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body == with.Moon.BodyName ? with.Moon : with.Planet, ut) % 360.0,
                        with.Moon.BodyName, way.WholeTurnOn(with.Moon.BodyName).Value)
                    : null;
            return with == null ? null : new LaunchSideTurn(climb.TurnDegrees(undockShiftSeconds), climb.HoldUT, with.Planet.BodyName,
                with.Planet.RotationPeriod, with.Moon.BodyName, with.Moon.RotationPeriod);
        }

        /// <summary>
        /// How far ahead of the loop clock an orbit flown before the undock is read: the ship on its way up, the docked
        /// ship and what was left in orbit go on by the live time since the launch, through the time left out of the stay
        /// and through the wait. 0 on every other unit, recording and instant. Pure.
        /// </summary>
        private static double ClimbLeadSeconds(in LoopUnit unit, double currentUT, double loopUT, IPlaybackTrajectory traj)
        {
            Parsek.Reaim.ClimbToStation climb = unit.MoonLaunch?.Climb;
            return climb != null && climb.IsFlownBefore(traj.StartUT) ? SinceTheLaunchLeadSeconds(unit, currentUT, loopUT) : 0.0;
        }

        // The live time since the launch under way, less what its clock has run.
        private static double SinceTheLaunchLeadSeconds(in LoopUnit unit, double currentUT, double loopUT)
        {
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            if (!frame.Resolved || Math.Abs(frame.LoopUT - loopUT) > CoastLeadAgreeSeconds)
                return 0.0;
            double lead = currentUT - (unit.LaunchUTForCycle(frame.CycleIndex) - unit.SpanStartUT) - loopUT;
            return Math.Abs(lead) > CoastLeadAgreeSeconds ? lead : 0.0;
        }

        /// <summary>Whether a member is drawn on an orbit where it was recorded in samples: it circles between two burns, or
        /// waits docked at a station (<see cref="Parsek.Reaim.ClimbStayOrbit"/>). The orbit is its line then, so
        /// the leg of its samples is not drawn and holds no icon.</summary>
        internal static bool FliesOffItsSamples(
            int committedIndex, IPlaybackTrajectory traj, double currentUT, double loopUT, LoopUnitSet units)
            => TryGetCirclingOrbit(committedIndex, traj, currentUT, loopUT, units, out _)
                || (traj != null && units != null && units.TryGetUnitForMember(committedIndex, out LoopUnit unit)
                    && (unit.MoonLaunch?.Climb?.PutsOnTheStayOrbit(traj, loopUT) == true
                        || unit.ArrivalTurnSource?.SecondWait?.PutsOnTheStayOrbit(traj, loopUT) == true));

        /// <summary>The live time launch <paramref name="cycle"/> of such a loop reaches <paramref name="recordedUT"/>.
        /// Pure.</summary>
        private static double ClimbLiveUT(in LoopUnit unit, long cycle, double recordedUT)
            => unit.LaunchUTForCycle(cycle) + CompressSpanUT(recordedUT, unit.LoiterCuts) - unit.SpanStartUT
                + (recordedUT > unit.MoonLaunch.Climb.HoldUT ? unit.MoonLaunch.WindowAt(cycle).WaitSeconds : 0.0);

        /// <summary>The live bounds of an orbit read with <see cref="ClimbLeadSeconds"/>. False for every other. Pure.</summary>
        private static bool TryGetClimbBounds(
            in LoopUnit unit, in OrbitSegment segment, double currentUT, double loopUT, ref double startUT, ref double endUT)
        {
            Parsek.Reaim.ClimbToStation climb = unit.MoonLaunch?.Climb;
            if (climb == null || !(loopUT >= segment.startUT && loopUT <= segment.endUT) || !climb.IsFlownBefore(segment.startUT))
                return false;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            if (!frame.Resolved || Math.Abs(frame.LoopUT - loopUT) > CoastLeadAgreeSeconds)
                return false;
            startUT = ClimbLiveUT(unit, frame.CycleIndex, segment.startUT);
            endUT = ClimbLiveUT(unit, frame.CycleIndex, segment.endUT);
            return true;
        }
    }
}
