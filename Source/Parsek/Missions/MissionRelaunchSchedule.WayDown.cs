using System.Collections.Generic;

namespace Parsek
{
    // How each launch flies the way down after a wait in a stretched or tilted orbit (WayDownCoast).
    internal sealed partial class MissionRelaunchSchedule
    {
        // The turn of the path has changed this soon after a wait, whichever kind it is.
        private const double PastTheWaitSeconds = LandingAfterLaps.StretchFromHoldSeconds;

        /// <summary>The ways down its launches begin beside the recorded place; empty for none. Set once, by the builder
        /// of the unit.</summary>
        internal IReadOnlyList<IWayDown> WaysDown { get; set; } = new IWayDown[0];

        /// <summary>What launch <paramref name="cycle"/>, which begins at <paramref name="spanStartUT"/> of the recording, is
        /// aimed by with its ways down; <paramref name="onTheWay"/> where they are flown as recorded.</summary>
        internal IAimedLaunch WithWaysDown(long cycle, double spanStartUT, IAimedLaunch onTheWay, ref double offsetSeconds)
        {
            if (WaysDown.Count == 0 || !TryGetLaunchUT(cycle, out double launchUT))
                return onTheWay;
            double offset = launchUT - spanStartUT;
            for (int i = 0; i < WaysDown.Count; i++)
                if (TryReadWait(cycle, offset, WaysDown[i], out double waitSeconds, out double turnedSeconds))
                    onTheWay = WaysDown[i].ForLaunch(offset, waitSeconds, turnedSeconds, onTheWay);
            if (double.IsNaN(offsetSeconds))
                offsetSeconds = offset;
            return onTheWay;
        }

        // How long the launch waits before that way down, and how much further its path is turned from then on, as the
        // seconds the body takes for that. False for one that does not wait there, or changes something on the way down.
        private bool TryReadWait(long cycle, double offset, IWayDown way, out double waitSeconds, out double turnedSeconds)
        {
            waitSeconds = 0.0;
            turnedSeconds = double.NaN;
            double past = way.WaitUT + PastTheWaitSeconds;
            if (TryGetMeetingLaunch(cycle, out LowOrbitMeeting.Launch launch))
            {
                foreach (PathChange c in launch.Changes)
                    if (LoopPathTurn.IsAt(c.AtUT, way.WaitUT))
                        waitSeconds += c.Seconds;
                    else if (c.AtUT > past && c.AtUT < way.EndUT)
                        return false;
                LoopPathTurn turn = PathTurnOf(way.RecordingId);
                turnedSeconds = TurnedAt(turn, launch, way, past) - TurnedAt(turn, launch, way, way.WaitUT);
                return waitSeconds > 0.0;
            }
            if (Landing?.Wait == null || Landing.Wait.HoldUT != way.WaitUT || !TryGetLaunchTiming(cycle, out LaunchTimingEntry timing))
                return false;
            waitSeconds = LandingWaitSeconds(timing);
            double late = ClockShiftAt(cycle, way.WaitUT);
            // Past the wait the path is over its ground again. The orbits up to it stand in space, or are turned with the
            // launch and not with the laps it changed.
            turnedSeconds = offset + ClockShiftAt(cycle, past)
                - (PathTurn == null ? 0.0
                    : PathTurn.At(way.WaitUT).SecondsAt(way.BodyName, offset + late) - late - StayCutSecondsBefore(way.WaitUT));
            return waitSeconds > 0.0;
        }

        // The turn of an orbit of the ship at that recorded instant.
        private double TurnedAt(LoopPathTurn turn, LowOrbitMeeting.Launch launch, IWayDown way, double ut)
        {
            double late = launch.LeavesAfterSeconds + launch.Path.LateAt(ut);
            return turn.At(ut).SecondsAt(way.BodyName, late - StayCutSecondsBefore(ut)) - launch.Path.KnobSeconds(turn, ut, late);
        }
    }
}
