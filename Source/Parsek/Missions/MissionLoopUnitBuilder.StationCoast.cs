using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The coast before a dock, aimed for each launch at the place its station has then (StationApproachCoast).
    internal static partial class MissionLoopUnitBuilder
    {
        // What the coasts to the docks after the first are aimed by; nothing where another planet's window aims the launch.
        private sealed class LaterCoastAim
        {
            internal IBodyInfo Bodies;
            internal MissionRelaunchSchedule Schedule;
            internal SpeedLimits Limits;

            internal static LaterCoastAim Of(in LaunchPlanRequest request, LaunchPlan launch)
                => launch.RelaunchSchedule == null || launch.RelaunchSchedule.DrawsEachLaunch ? null
                    : new LaterCoastAim { Bodies = request.Bodies, Schedule = launch.RelaunchSchedule, Limits = request.Limits };
        }

        // The coasts of the ship to a dock after the first one. A plan that is guided along the station's orbit needs none.
        private static void AimCoastToLaterStation(
            LoopStationApproachPlan plan, in StationLockResult reading, LaterCoastAim by, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            if (by == null || plan == null || plan.FramesAlongOrbit)
                return;
            plan.ReadsItsOwnTurn = true;
            AimCoastToStation(plan, reading, tree, windows, committed, by.Bodies, by.Schedule, by.Limits);
        }

        /// <summary>Gives <paramref name="plan"/> its coasts when the ship docks with a real station and
        /// coasts to it on its own path. Leaves it as it is otherwise. Where every launch changes the laps of its low orbit
        /// no coast is aimed: a ship that was beside the station for its last seconds alone is guided along the station's
        /// orbit before them, or it would cross from its own path in those seconds.</summary>
        private static void AimCoastToStation(
            LoopStationApproachPlan plan, in StationLockResult stationLock, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, MissionRelaunchSchedule schedule, in SpeedLimits limits)
        {
            // The ramp lies on one side of the wait: across it the clock would read the launch before it has waited.
            double waitUT = plan == null ? double.NegativeInfinity
                : (schedule.LadderGrid as LowOrbitMeeting)?.LastWaitBefore(plan.DockUT) ?? double.NegativeInfinity;
            if (plan != null)
                plan.RampStartUT = Math.Max(plan.RampStartUT, waitUT);
            if (plan == null || plan.AsRecorded || !stationLock.HaveMeeting || !(bodyInfo is IStationGeometrySource source)
                || !windows.TryGetValue(plan.CarrierIndex, out GhostPlaybackLogic.LoopUnit.MemberWindow window))
                return;
            TrajectoryMath.BoundaryFrame.BodyRotation? body = source.BodyRotationOf(stationLock.Meeting.BodyName);
            if (schedule.HasPhasingKnob && plan.IsTurnedRound)
            {
                GuideOntoTheStation(plan, source, double.NaN, committed[plan.CarrierIndex], window.StartUT, plan.CarrierRecordingId);
                return;
            }
            // The low orbit a launch is turned in stays as it was flown.
            double fromUT = Math.Max(window.StartUT, waitUT);
            string reason = "the body is not known";
            if (body.HasValue)
                plan.Coast = StationApproachCoast.TryBuild(
                    plan, stationLock.Meeting, source.ReadStationOrbit(plan.StationPid, plan.StationGuid), body.Value,
                    committed[plan.CarrierIndex], fromUT, tree, out reason, limits);
            if (!SuppressLogging)
                ParsekLog.Verbose(LoopStationAnchor.Tag,
                    $"coast to the station: carrier=#{plan.CarrierIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"rec={plan.CarrierRecordingId} " + (plan.Coast != null ? "is aimed for each launch" : "as recorded: " + reason));
        }
    }
}
