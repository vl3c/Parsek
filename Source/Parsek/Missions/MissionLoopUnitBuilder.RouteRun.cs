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
            if (unit.EarlierRun == null && last != null && last.Finishing == null && LosesItsShip(last.Unit, unit, nowUT, out double launchUT, out double untilUT, !double.IsNaN(mission.RouteShipsFromUT)))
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
            in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double nowUT, out double launchUT, out double untilUT,
            bool hasFurtherShips = true)
        {
            launchUT = untilUT = double.NaN;
            // Of several ships each flies on as it left by itself (KeepsShipOfSeveral). The one of a route that is to get more of them
            // ends its run first: the launches of several are counted from their own first.
            if (was.EarlierRun != null || WindowsPerLaunch(was) > 1 || (hasFurtherShips && WindowsPerLaunch(unit) > 1))
                return false;
            if (!TryGetRunUnderWay(was, nowUT, out launchUT, out untilUT, out double recordedUT))
            {
                if (HasYetToLeave(was, unit, nowUT, out launchUT, out untilUT, out _))
                    return true;
                // Its run is over, and the other clock would have it on its way again.
                launchUT = GhostPlaybackLogic.LastLoopLaunchUT(was, nowUT);
                untilUT = nowUT;
                return was.IsReaim && unit.IsReaim && TryGetRunUnderWay(unit, nowUT, out double againUT, out _)
                    && Math.Abs(againUT - launchUT) < SameWindowSeconds(unit, was);
            }
            return IsLostIn(was, launchUT, untilUT, recordedUT, unit, nowUT);
        }

        // No ship of `was` is on its way, and `unit` has one in the middle of a run that by `was` leaves at launchUT, later: a push has put
        // that launch before the push itself. It leaves as it was announced, for no ship is found on a way it never set out on.
        private static bool HasYetToLeave(
            in GhostPlaybackLogic.LoopUnit was, in GhostPlaybackLogic.LoopUnit unit, double nowUT,
            out double launchUT, out double untilUT, out double unitUntilUT)
        {
            launchUT = untilUT = unitUntilUT = double.NaN;
            if (!TryGetRunUnderWay(unit, nowUT, out double leftUT, out unitUntilUT) || nowUT - leftUT <= SameShipSeconds)
                return false;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(was, nowUT);
            return !double.IsNaN(nextUT) && TryGetRunUnderWay(was, nextUT + SameClockSeconds, out launchUT, out untilUT)
                && Math.Abs(WindowOfRunUT(was, nextUT + SameClockSeconds, launchUT) - WindowOfRunUT(unit, nowUT, leftUT)) < SameWindowSeconds(unit, was);
        }

        private static bool IsLostIn(
            in GhostPlaybackLogic.LoopUnit was, double launchUT, double untilUT, double recordedUT, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            bool coasts = was.IsReaim && unit.IsReaim && IsBetweenPlanets(was, recordedUT), fliesOn = was.IsReaim && unit.IsReaim && OnlyItsStartMoved(was, unit, recordedUT);
            return !TryGetRunUnderWay(unit, nowUT, out double readUT, out double readUntilUT, out double readAtUT)
                || Math.Abs(readUT - launchUT) > (coasts || fliesOn ? SameWindowSeconds(unit, was) : SameShipSeconds)
                // Drawn as it left to the end of its run, it would be found on its way once more where the other clock ends later.
                || (fliesOn && Math.Abs(readUntilUT - untilUT) > SameClockSeconds)
                || (!coasts && IsAtAnotherTimeThere(was, recordedUT, unit, readAtUT))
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

        // The other planet is no coast to go over in: what a pushed station changes of the waits there puts the ship at another place at
        // once. Docked by both it is at the station all the same, and may leave at another time.
        private static bool IsAtAnotherTimeThere(
            in GhostPlaybackLogic.LoopUnit was, double recordedUT, in GhostPlaybackLogic.LoopUnit unit, double readAtUT)
        {
            if (!was.IsReaim || !unit.IsReaim || !(was.ReaimPlan is ReaimMissionPlan plan) || recordedUT < plan.RecordedArrivalUT
                || Math.Abs(readAtUT - recordedUT) <= SameClockAtSeconds)
                return false;
            LoopStationApproachPlan at = LastDockBefore(was, recordedUT);
            LoopStationApproachPlan same = at == null ? null : SameDockOf(unit, at);
            return same == null || IsOver(at, recordedUT) || readAtUT < same.DockUT || IsOver(same, readAtUT);
        }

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
