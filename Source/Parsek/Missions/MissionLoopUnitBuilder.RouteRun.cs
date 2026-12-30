using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A supply ship on its way whose launch is none of its route's any more, because a station was pushed.
    internal static partial class MissionLoopUnitBuilder
    {
        // A launch moved by less is the same ship's, which then goes over to its new path (BesideStationPaths.GoOverFrom).
        private const double SameShipSeconds = 60.0;

        /// <summary>
        /// Whether the ship of a supply route that is on its way has no launch in <paramref name="unit"/>. The launches of a
        /// route are worked out from its stations, so a push may make all of them others while the station is still in reach:
        /// that ship ends its run as it left and is paid for it (<c>RouteOrchestrator.SettleHandOver</c>), and the first of
        /// the others leaves after it (<paramref name="timing"/>), as a loop does (<see cref="FinishesItsRun"/>). Every later
        /// build of the session keeps that until the route counts from the new launches, which moves its anchor.
        /// </summary>
        private static bool FinishesItsLostRun(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed,
            IStationGeometrySource source, out UnitTiming timing)
        {
            timing = default;
            double nowUT = mission.RouteLadderBuildUT;
            if (!(nowUT > 0.0))
                return false;
            string flight = FlightKey(mission, unit, committed);
            StationLaunchCommitment.LoopRun last = StationLaunchCommitment.RouteRunOf(mission.Id, flight);
            var now = new StationLaunchCommitment.LoopRun
            {
                Flight = flight, Unit = unit, OwnClock = unit, Stations = ReadStations(unit, source),
                Finishing = last?.Finishing, LaunchesFromUT = last?.LaunchesFromUT ?? 0.0, FinishingStations = last?.FinishingStations,
            };
            if (unit.EarlierRun == null && last != null && last.Finishing == null && LosesItsShip(last.Unit, unit, nowUT, out double launchUT, out double untilUT))
            {
                GhostPlaybackLogic.LoopUnit flying = last.Unit;
                now.FinishingStations = last.Stations;
                now.LaunchesFromUT = LaunchesFrom(untilUT, launchUT, flying.RelaunchSchedule?.MinSpacingSeconds > 0.0
                    ? flying.RelaunchSchedule.SpacingAfterLaunchAt(launchUT) : 0.5 * WindowSeconds(flying));
                now.Finishing = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, now.LaunchesFromUT);
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' the launches of the route changed with its stations: the ship launched at " +
                        $"{launchUT.ToString("F1", CultureInfo.InvariantCulture)} ends its run at {untilUT.ToString("F1", CultureInfo.InvariantCulture)}, " +
                        $"new launches from {now.LaunchesFromUT.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            now.Finishing = MarkStations(now.Finishing, mission, source, now.FinishingStations, nowUT, StationWithinReachMeters);
            StationLaunchCommitment.KeepRouteRun(mission.Id, now);
            if (now.Finishing == null || unit.EarlierRun != null)
                return false;
            timing = UnitTiming.From(now.LaunchesFromUT, now.Finishing);
            return true;
        }

        // One ship at most is on its way, and the other clock has none that left when it did, or has it past the station it is
        // docked at. Between planets a launch may move by days within its window.
        private static bool LosesItsShip(
            in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double nowUT, out double launchUT, out double untilUT)
        {
            launchUT = untilUT = double.NaN;
            if (was.EarlierRun != null || WindowsPerLaunch(was) > 1 || WindowsPerLaunch(unit) > 1
                || !TryGetRunUnderWay(was, nowUT, out launchUT, out untilUT))
                return false;
            double near = was.IsReaim && unit.IsReaim ? SameWindowSeconds(unit, was) : SameShipSeconds;
            return !TryGetRunUnderWay(unit, nowUT, out double readUT, out _) || Math.Abs(readUT - launchUT) > near
                || (DockedAt(was, nowUT) is LoopStationApproachPlan at && !at.AsRecorded && !IsSameDock(at, DockedAt(unit, nowUT)));
        }

        private static bool IsSameDock(LoopStationApproachPlan a, LoopStationApproachPlan b)
            => b != null && a.StationPid == b.StationPid && Math.Abs(a.DockUT - b.DockUT) <= SameClockSeconds;

        // The station the ship in the air is docked at, by a launch that comes to it.
        private static LoopStationApproachPlan DockedAt(in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (!TryGetRunUnderWay(unit, nowUT, out _, out _, out double recordedUT))
                return null;
            LoopStationApproachPlan at = LastDockBefore(unit, recordedUT);
            return at != null && !(recordedUT >= at.DockedHoldEndUT)
                && unit.Launches.TryGetActiveStationLeftover(nowUT, at.LaterDock, out _, out _) ? at : null;
        }

        private static LoopStationApproachPlan LastDockBefore(in GhostPlaybackLogic.LoopUnit unit, double recordedUT)
        {
            LoopStationApproachPlan at = null;
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.DockUT <= recordedUT && (at == null || plan.DockUT > at.DockUT))
                    at = plan;
            return at;
        }
    }
}
