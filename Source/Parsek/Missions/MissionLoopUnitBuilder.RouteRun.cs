using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // A supply ship on its way whose launch is none of its route's any more, because a station was pushed.
    internal static partial class MissionLoopUnitBuilder
    {
        // A launch moved by less is the same ship's, which then goes over to its new path (IPathCrossOvers).
        private const double SameShipSeconds = 60.0;

        /// <summary>
        /// Whether the ship of a supply route that is on its way is lost in <paramref name="unit"/>. The launches of a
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
            // Out of reach it holds, and no ship leaves by these launches. Back in reach it goes on by those from before.
            if (last?.Finishing == null && StationLoopCancel.RouteBackingMissesAStation(mission.Id))
                return false;
            var now = new StationLaunchCommitment.LoopRun
            {
                Flight = flight, Unit = unit, OwnClock = unit, Stations = ReadStations(unit, source),
                Finishing = last?.Finishing, LaunchesFromUT = last?.LaunchesFromUT ?? 0.0, FinishingStations = last?.FinishingStations,
                By = source as StationReadings, FinishingBy = last?.FinishingBy, FinishingKept = last?.FinishingKept, FinishingFromUT = last?.FinishingFromUT ?? 0.0,
            };
            if (unit.EarlierRun == null && last != null && last.Finishing == null && LosesItsShip(last.Unit, unit, nowUT, out double launchUT, out double untilUT))
            {
                GhostPlaybackLogic.LoopUnit flying = last.Unit;
                now.FinishingStations = last.Stations;
                now.FinishingBy = last.By;
                now.FinishingKept = last.Kept;
                now.LaunchesFromUT = LaunchesFrom(untilUT, launchUT, flying.RelaunchSchedule?.MinSpacingSeconds > 0.0
                    ? flying.RelaunchSchedule.SpacingAfterLaunchAt(launchUT) : 0.5 * WindowSeconds(flying));
                now.Finishing = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, now.LaunchesFromUT);
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' the launches of the route changed with its stations: the ship launched at " +
                        $"{launchUT.ToString("F1", CultureInfo.InvariantCulture)} ends its run at {untilUT.ToString("F1", CultureInfo.InvariantCulture)}, " +
                        $"new launches from {now.LaunchesFromUT.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            now.Finishing = MarkStations(now.Finishing, mission, source, now.FinishingStations, nowUT);
            StationLaunchCommitment.KeepRouteRun(mission.Id, now);
            if (now.Finishing == null || unit.EarlierRun != null)
                return false;
            timing = UnitTiming.From(now.LaunchesFromUT, now.Finishing);
            return true;
        }

        // One ship at most is on its way, and the other clock has none that left when it did, no longer takes it to a station it
        // is to meet or is docked at, aims it from another place on, or waits another time on the orbit it goes round now. Between
        // planets a launch may move by days within its window: the ship has the weeks of that coast to go over. Round the planet it
        // left it has not.
        internal static bool LosesItsShip(
            in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double nowUT, out double launchUT, out double untilUT)
        {
            launchUT = untilUT = double.NaN;
            if (was.EarlierRun != null || WindowsPerLaunch(was) > 1 || WindowsPerLaunch(unit) > 1
                || !TryGetRunUnderWay(was, nowUT, out launchUT, out untilUT, out double recordedUT))
                return false;
            double near = was.IsReaim && unit.IsReaim && (IsBetweenPlanets(was, recordedUT) || OnlyItsStartMoved(was, unit, recordedUT)) ? SameWindowSeconds(unit, was) : SameShipSeconds;
            return !TryGetRunUnderWay(unit, nowUT, out double readUT, out _, out double readAtUT) || Math.Abs(readUT - launchUT) > near
                || (!StaysOnItsWay(unit, nowUT) && MissesADock(was, recordedUT, unit, readAtUT, nowUT))
                || !MissionRelaunchSchedule.AimsFromTheSamePlace(was.RelaunchSchedule, unit.RelaunchSchedule, nowUT, recordedUT)
                || (GhostPlaybackLogic.CirclesNow(was, nowUT, recordedUT) && WaitsAnotherTime(was, unit, recordedUT, nowUT));
        }

        // It comes to the same stations and only its start was timed by the pushed one: it flies on as it left (KeepsTheWayOut).
        // The station it leaves the planet from may still be ahead of it, and is then one it is to meet.
        private static bool OnlyItsStartMoved(in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double recordedUT)
            => was.MoonLaunch?.Station != null && recordedUT > was.MoonLaunch.Station.UndockUT && SameArrivalStation(was, unit);

        private static bool IsBetweenPlanets(in GhostPlaybackLogic.LoopUnit unit, double recordedUT)
            => unit.ReaimPlan is ReaimMissionPlan plan && recordedUT >= plan.RecordedSoiExitUT && recordedUT < plan.RecordedArrivalUT;

        // Between two docks it flies on as it left without a run of its own, and its launch keeps its number (KeepsShipOnItsWay).
        private static bool StaysOnItsWay(in GhostPlaybackLogic.LoopUnit unit, double nowUT)
            => TurnsWithStations(unit) && TryGetWayUnderWay(unit, nowUT, out _);

        // The same launch by both clocks, for a loop: it would go to where the station was, and leave from where it is.
        private static bool MissesADock(in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
            => TryGetRunUnderWay(was, nowUT, out _, out _, out double recordedUT) && TryGetRunUnderWay(unit, nowUT, out _, out _, out double readAtUT)
                && MissesADock(was, recordedUT, unit, readAtUT, nowUT);

        // A dock the ship is still to make, or is at, by the first clock and not by the second, or is over by that one. A ship that
        // is turned at each dock leaves the one it is at with its station, however far that one's orbit of today puts it.
        private static bool MissesADock(
            in GhostPlaybackLogic.LoopUnit was, double recordedUT, in GhostPlaybackLogic.LoopUnit unit, double readAtUT, double nowUT)
        {
            for (LoopStationApproachPlan plan = was.StationApproach; plan != null; plan = plan.Next)
            {
                if (plan.AsRecorded || IsOver(plan, recordedUT) || !Meets(was, plan, nowUT)
                    || (recordedUT >= plan.DockUT && TurnedWithStations(was) != null && TurnedWithStations(unit) != null))
                    continue;
                LoopStationApproachPlan same = SameDockOf(unit, plan);
                if (same == null || IsOver(same, readAtUT) || !Meets(unit, same, nowUT))
                    return true;
            }
            return false;
        }

        private static bool IsOver(LoopStationApproachPlan plan, double recordedUT)
            => recordedUT >= (double.IsNaN(plan.DockedHoldEndUT) ? double.PositiveInfinity : plan.DockedHoldEndUT);

        private static bool Meets(in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan, double nowUT)
            => unit.Launches.TryGetActiveStationLeftover(nowUT, plan.LaterDock, out _, out _);

        private static bool WaitsAnotherTime(
            in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double recordedUT, double nowUT)
        {
            if (!SameTurnAt(was, unit, nowUT))
                return true;
            for (LoopStationApproachPlan plan = was.StationApproach; plan != null; plan = plan.Next)
                if (plan.DockUT > recordedUT && was.Launches.TryGetActive(nowUT, out long flown) && unit.Launches.TryGetActive(nowUT, out long flies)
                    && was.Launches.TryGetEventUT(flown, plan.DockUT, out double docksUT)
                    && !(unit.Launches.TryGetEventUT(flies, plan.DockUT, out double nowDocksUT)
                        && Math.Abs(docksUT - nowDocksUT) <= SameClockAtSeconds))
                    return true;
            return false;
        }

        // The station a flight starts docked at has no dock moment, by either clock.
        private static LoopStationApproachPlan SameDockOf(in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan dock)
        {
            LoopStationApproachPlan at = unit.StationApproach;
            while (at != null && !(at.StationPid == dock.StationPid
                    && (Math.Abs(at.DockUT - dock.DockUT) <= SameClockSeconds || (double.IsNaN(at.DockUT) && double.IsNaN(dock.DockUT)))))
                at = at.Next;
            return at;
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
