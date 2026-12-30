using System;
using System.Collections.Generic;

namespace Parsek
{
    // The later docks of a flight that comes back to the station its launches are timed to. Nothing between the two docks
    // changes how the ship and the station stand to each other, so it is there in time; but on a tilted or oval orbit the
    // turned path passes some kilometres beside it, and the last stretch is drawn against the real one as at the first dock.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>The unit's approaches with those at each dock after <paramref name="firstDockUT"/> with the station of
        /// <paramref name="first"/>. They carry the time error of the timed station
        /// (<see cref="LoopStationApproachPlan.LaterDock"/> <paramref name="timedDock"/>). Only those before
        /// <paramref name="beforeUT"/>.</summary>
        private static LoopStationApproachPlan AddDocksBack(
            LoopStationApproachPlan approaches, in StationLockResult first, double firstDockUT, in LaunchPlanRequest request,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int timedDock = 0, double beforeUT = double.PositiveInfinity,
            LaterCoastAim aim = null)
        {
            if (!(request.Bodies is IStationGeometrySource source))
                return approaches;
            LoopStationApproachPlan last = LastOf(approaches);
            foreach (StationLockFocus dock in DocksBackAt(request.Trip ?? request.ReadTrip, first, firstDockUT))
            {
                if (!(dock.DockUT < beforeUT) || LeavesOutTimeBetween(firstDockUT, dock.DockUT, cuts))
                    break;
                StationLockResult read = StationOriginLock.ReadDock(
                    dock, "the dock back at the station did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed, source);
                LoopStationApproachPlan back = LaterApproach(
                    read, timedDock, last, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                if (back == null)
                    continue;
                GuideOntoTheStation(back, read, request);
                AimCoastToLaterStation(back, read, aim, request.Tree, request.MemberWindowByIndex, request.Committed);
                if (last == null)
                    approaches = back;
                else
                    last.Next = back;
                last = back;
            }
            return approaches;
        }

        // The same for a flight round one planet. Where its launches time a later dock by itself, on the way to a second
        // station, that one has its approach already, and those looked for are the ones back at that station. One that waits,
        // or is turned otherwise, between the two docks comes back as that says.
        private static LoopStationApproachPlan AddDocksBackHere(
            LoopStationApproachPlan approaches, in StationLockResult first, in LaunchPlanRequest request, LaunchPlan launch)
        {
            bool second = launch.LaterDockLock.HaveCandidate;
            if (approaches == null || (second && (!launch.LaterDockLock.HaveMeeting || launch.FurtherDockLocks?.Count > 0)))
                return approaches;
            MissionRelaunchSchedule schedule = launch.RelaunchSchedule;
            StationLockResult timed = second ? launch.LaterDockLock : first;
            // From the dock itself: the meeting is minutes before it, and the dock would count as one back at its station.
            double firstDockUT = !second ? approaches.DockUT : timed.HaveDock ? timed.Dock.UT : timed.Meeting.UT;
            List<StationLockFocus> docks = DocksBackAt(request.Trip ?? request.ReadTrip, timed, firstDockUT);
            if (docks.Count == 0)
                return approaches;
            double lastUT = docks[docks.Count - 1].DockUT;
            return StaysWithItsStation(schedule, firstDockUT, lastUT)
                ? AddDocksBack(approaches, timed, firstDockUT, request, launch.LoiterCuts, second ? 1 : 0, aim: LaterCoastAim.Of(request, launch)) : approaches;
        }

        // Nothing between those two docks takes the ship off the station: no wait in another orbit, and no other turn.
        private static bool StaysWithItsStation(MissionRelaunchSchedule schedule, double fromUT, double toUT)
        {
            var meeting = schedule.LadderGrid as LowOrbitMeeting;
            return meeting?.WaitsBesideItsStation(fromUT, toUT) == true
                || (!((meeting?.LastWaitBefore(toUT) ?? double.NegativeInfinity) > fromUT)
                    && ReferenceEquals(schedule.PathTurn?.At(fromUT), schedule.PathTurn?.At(toUT)));
        }

        // The docks back at the station of a moon before the flight goes on to one round the planet. Where the flight
        // started at the moon's station it left that one in its place, and the plan so far has the other one alone.
        private static LoopStationApproachPlan AddDocksBackAtTheMoon(
            LoopStationApproachPlan approaches, in StationLockResult first, in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (approaches == null || !(launch.RelaunchSchedule.LadderGrid is MoonMeeting))
                return approaches;
            bool goesOn = launch.LaterDockLock.HaveMeeting, startsThere = !goesOn && request.OriginRead && request.OriginLock.HaveMeeting;
            if (!goesOn && !startsThere)
                return approaches;
            StationLockResult atTheMoon = goesOn ? first : request.OriginLock;
            double fromUT = goesOn ? approaches.DockUT : atTheMoon.Meeting.UT;
            double untilUT = goesOn ? launch.LaterDockLock.Meeting.UT : first.Meeting.UT;
            List<StationLockFocus> docks = DocksBackAt(request.Trip ?? request.ReadTrip, atTheMoon, fromUT).FindAll(d => d.DockUT < untilUT);
            if (docks.Count == 0 || !StaysWithItsStation(launch.RelaunchSchedule, fromUT, docks[docks.Count - 1].DockUT))
                return approaches;
            LoopStationApproachPlan back = AddDocksBack(
                goesOn ? approaches : null, atTheMoon, fromUT, request, launch.LoiterCuts, beforeUT: untilUT, aim: LaterCoastAim.Of(request, launch));
            if (goesOn || back == null)
                return approaches;
            for (LoopStationApproachPlan plan = back; plan != null; plan = plan.Next)
                plan.IsStartDock = true;
            LastOf(back).Next = approaches;
            return back;
        }

        // A flight recorded from an orbit on, whose first dock is with the station of a moon it is timed to.
        private static bool ComesToTheMoonsStationFirst(in LaunchPlanRequest request, LaunchPlan launch)
            => launch.RelaunchSchedule.LadderGrid is MoonMeeting moon && !double.IsNaN(request.Trip?.StartDockUT ?? double.NaN)
                && request.OriginLock.HaveMeeting && moon.IsAtTheMoon(request.OriginLock.Meeting.UT);

        private static LoopStationApproachPlan LastOf(LoopStationApproachPlan plan)
        {
            while (plan?.Next != null)
                plan = plan.Next;
            return plan;
        }

        /// <summary>Laps left out between two recorded instants: they take a station off its recorded place at the
        /// second one. Pure.</summary>
        internal static bool LeavesOutTimeBetween(double fromUT, double toUT, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts)
            => GhostPlaybackLogic.CompressSpanUT(toUT, cuts) - GhostPlaybackLogic.CompressSpanUT(fromUT, cuts)
                < toUT - fromUT - StationOriginLock.UndockMatchSeconds;

        /// <summary>The docks with the station of <paramref name="first"/> after <paramref name="firstDockUT"/>, in order: at
        /// the end of a flight away from it and back, and at later stops there. Pure.</summary>
        internal static List<StationLockFocus> DocksBackAt(MissionTrip trip, in StationLockResult first, double firstDockUT)
        {
            var docks = new List<StationLockFocus>();
            uint pid = first.Candidate.StationPid;
            string guid = first.Candidate.StationGuid;
            foreach (MissionTripStop stop in trip?.Stops ?? new List<MissionTripStop>())
            {
                if (stop.OnGround || !stop.Station.Is(pid, guid))
                    continue;
                Add(stop, stop.DockUT);
                foreach (KeyValuePair<double, double> away in stop.Away)
                    Add(stop, away.Value);
            }
            return docks;

            void Add(MissionTripStop stop, double dockUT)
            {
                if (dockUT > firstDockUT + StationOriginLock.UndockMatchSeconds)
                    docks.Add(new StationLockFocus { StationPid = stop.StationPid, StationGuid = stop.StationGuid, DockUT = dockUT });
            }
        }
    }
}
