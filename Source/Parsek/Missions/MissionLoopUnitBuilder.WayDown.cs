using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The way down after a wait that leaves its orbit beside the recorded place (WayDownCoast).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Gives <paramref name="schedule"/> the ways down its launches begin beside their recorded place: after the
        /// wait before a landing, and after a wait for the ground in a stretched or tilted low orbit. Launches and
        /// times are not changed.</summary>
        private static void AimWaysDown(
            MissionRelaunchSchedule schedule, IReadOnlyList<int> memberIndices, IReadOnlyList<Recording> committed,
            RecordingTree tree, IBodyInfo bodyInfo, Mission mission, SpeedLimits speeds)
        {
            if (schedule == null || !(bodyInfo is IStationGeometrySource source))
                return;
            var ways = new List<WayDownCoast>();
            var flown = new List<Recording>();
            foreach (int m in memberIndices)
                if (m >= 0 && m < committed.Count)
                    flown.Add(committed[m]);
            LandingAfterLaps landing = schedule.Landing;
            if (landing?.Wait != null)
                Add(landing.Wait.HoldUT, landing.Lander, landing.Wait.BodyName);
            if (schedule.LadderGrid is TurnedStationsLaunch stations)
                foreach (KeyValuePair<LandingWait, uint> down in stations.WaysDown)
                    Add(down.Key.HoldUT, down.Value, down.Key.BodyName);
            if (schedule.LadderGrid is LowOrbitMeeting meeting)
                foreach (LowOrbitWait wait in meeting.LowOrbitWaits)
                    if (wait != null && wait.LeavesBesideItsPlace)
                        Add(wait.LeaveUT, wait.Ship, wait.BodyName);
            schedule.WaysDown = ways;

            void Add(double waitUT, uint ship, string bodyName)
            {
                WayDownCoast way = ReadWayDown(waitUT, ship, bodyName, flown, tree, bodyInfo, speeds, out string reason);
                if (way != null)
                    ways.Add(way);
                if (!SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity", $"MissionLoopUnit: mission='{mission.Name}' way down after the wait at "
                        + waitUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " on " + bodyName + ": "
                        + (way != null ? "begins where the ship is [" + way + "]" : "as recorded: " + reason));
            }
        }

        private static WayDownCoast ReadWayDown(
            double waitUT, uint ship, string bodyName, IReadOnlyList<Recording> flown, RecordingTree tree, IBodyInfo bodyInfo, SpeedLimits speeds,
            out string reason)
        {
            BodyOrbitLimits? limits = OrbitLimitsOf(bodyInfo, bodyName);
            TrajectoryMath.BoundaryFrame.BodyRotation? body = (bodyInfo as IStationGeometrySource)?.BodyRotationOf(bodyName);
            reason = "the body is not known";
            return !limits.HasValue || !body.HasValue ? null : WayDownCoast.TryBuild(
                waitUT, ship, body.Value, limits.Value.HasAtmosphere ? limits.Value.Radius + limits.Value.AtmosphereDepth : 0.0,
                flown, tree?.BranchPoints, tree?.Recordings?.Values, out reason, speeds);
        }

        // The same for a landing after stations, which settle its launch: the wait looks for a pass from which it leads on without a step.
        private static WayDownCoast WayDownAfter(LandingWait wait, uint ship, IEnumerable<int> members, IReadOnlyList<Recording> committed, RecordingTree tree,
            IBodyInfo bodyInfo, SpeedLimits speeds)
        {
            var flown = new List<Recording>();
            foreach (int m in members)
                flown.Add(committed[m]);
            return ReadWayDown(wait.HoldUT, ship, wait.BodyName, flown, tree, bodyInfo, speeds, out _);
        }
    }
}
