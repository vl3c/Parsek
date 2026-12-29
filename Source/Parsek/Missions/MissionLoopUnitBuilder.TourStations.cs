using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The stations a flight past other planets docks with (docs/dev/plans/plan-slingshot-missions.md, "Docks"): each is a
    // thing the part of the flight near its planet has to find in place, like the ground of a landing.
    internal static partial class MissionLoopUnitBuilder
    {
        // As long as a loop waits for a launch at the most (TourSearch.WaitYearsSlow), in seconds of Kerbin's years.
        private const double YearsAhead = TourSearch.WaitYearsSlow * 9203545.0;

        private static readonly Dictionary<string, TourStation> tourStations = new Dictionary<string, TourStation>(StringComparer.Ordinal);

        /// <summary>
        /// Reads the station the flight leaves and those it docks with round the planets it comes to: when each is where the
        /// flight had it, and the readings its last stretch is drawn by. Returns why not, when it meets one a launch cannot be
        /// timed to: moved (a supply route holds then), or on an orbit no turn of the way in follows. Null when all is well.
        /// </summary>
        private static string ReadTourStations(in LaunchPlanRequest request, out List<TourTie> ties, out List<StationLockResult> docks)
        {
            ties = new List<TourTie>();
            docks = new List<StationLockResult>();
            // A loop's docked time is left out only before or after the flight, so it moves nothing that is timed: it is played.
            if (request.LeavesDockedTimeOut && !request.Settings.CountsFromItsAnchor)
                return "docked time is left out";
            var source = request.Bodies as IStationGeometrySource;
            string why = null;
            var read = new List<StationLockResult>();
            List<StationLockFocus> flown = StationsAsFlown.DocksOf(
                request.ReadTrip ?? request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed);
            foreach (StationLockFocus dock in flown)
            {
                if (source == null)
                    return "no live orbits to read";
                read.Add(StationOriginLock.ReadDock(
                    dock, "the dock did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed, source));
            }
            if (!request.Settings.ReadsStationsAsFlown)
                HoldByEveryDock(request, read);
            if (source != null && TryReadStartStation(request, source, out StationLockResult start))
                why = AddTie(request, source, start, start.Candidate.UT, true, ties);
            else if (request.OriginRead)
                why = "the one it leaves cannot be read";
            if (why != null)
                return why;
            bool found = ties.Count > 0 || request.StationLock.HaveCandidate && StationLoopCancel.IsGroundMeeting(request.StationLock.Candidate);
            for (int i = 0; i < read.Count; i++)
            {
                StationLockResult dock = read[i];
                found = true;
                // The ground of a base is in place at every landing already.
                if (dock.HaveMeeting && StationLoopCancel.IsGroundMeeting(dock.Candidate))
                    continue;
                if (!dock.HaveMeeting)
                    return "a dock is not read: " + dock.Reason;
                docks.Add(dock);
                // Docked, the ship goes round with it, and one that flies off for a while finds it where it is then: nothing
                // between the first dock and the last undock may move against it.
                MissionTripStop stop = (request.ReadTrip ?? request.Trip)?.StopAt(flown[i].DockUT);
                why = AddTie(request, source, dock, flown[i].DockUT, false, ties);
                for (int a = 0; why == null && stop != null && a < stop.Away.Count; a++)
                    why = AddTie(request, source, dock, stop.Away[a].Key, true, ties)
                        ?? AddTie(request, source, dock, stop.Away[a].Value, false, ties);
                if (why == null && stop != null && stop.UndockUT > flown[i].DockUT)
                    why = AddTie(request, source, dock, stop.UndockUT, true, ties);
                if (why != null)
                    return why;
            }
            return found || !(request.HasDestinationStation || request.StationLock.HaveCandidate) ? null : "no dock was found";
        }

        // The recordings of the real stations a launch meets. One that is flown to as recorded is a ghost of the flight.
        private static HashSet<string> StationsMetBy(in LaunchPlanRequest request, List<StationLockResult> docks)
        {
            var met = new HashSet<string>(StringComparer.Ordinal);
            foreach (StationLockFocus dock in StationsAsFlown.DocksOf(
                         request.ReadTrip ?? request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed))
                if (!docks.Exists(d => d.AsRecorded && MissionPeriodicity.IsSameAnchorIdentity(
                        d.Candidate.StationPid, d.Candidate.StationGuid, dock.StationPid, dock.StationGuid)))
                    met.UnionWith(RecordingsOf(dock.StationPid, dock.StationGuid, request.Committed));
            if (request.Bodies is IStationGeometrySource source && TryReadStartStation(request, source, out StationLockResult start)
                && !start.AsRecorded)
                met.UnionWith(RecordingsOf(start.Candidate.StationPid, start.Candidate.StationGuid, request.Committed));
            return met;
        }

        // Every station a supply route docks with holds it while that one is off its orbit, and times its launches: the route's own
        // readings are of its destination and of the next one it was told. Of the others the one that is off speaks, else the first,
        // so that a hold ends when that one is back.
        private static void HoldByEveryDock(in LaunchPlanRequest request, List<StationLockResult> read)
        {
            StationLockMemo.RememberDocks(request.Mission.Id, read);
            StationLockResult? says = null;
            foreach (StationLockResult dock in read)
            {
                // A lock that names two stations has read neither (StationLockState.MultipleStations).
                if (!dock.HaveMeeting || StationLoopCancel.IsGroundMeeting(dock.Candidate)
                    || request.StationLock.HaveMeeting && MissionPeriodicity.IsSameAnchorIdentity(
                        dock.Candidate.StationPid, dock.Candidate.StationGuid,
                        request.StationLock.Candidate.StationPid, request.StationLock.Candidate.StationGuid))
                    continue;
                bool isOff = dock.Match.Class != StationOrbitClass.Match;
                if (says == null || isOff)
                    says = dock;
                if (isOff)
                    break;
            }
            if (says.HasValue)
                StationLoopCancel.ObserveRouteBackingNext(request.Mission, says.Value, request.Committed);
        }

        // One station, at the recorded instant the ship docked with it or left it.
        private static string AddTie(in LaunchPlanRequest request, IStationGeometrySource source, in StationLockResult read,
            double recordedUT, bool undocks, List<TourTie> ties)
        {
            if (recordedUT > request.SpanEndUT || undocks && recordedUT == request.SpanEndUT)
                return null;
            if (read.Match.Class != StationOrbitClass.Match)
                return "one is " + read.Match.Class;
            StationLiveOrbit live = source.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = source.BodyRotationOf(read.Meeting.BodyName);
            // The orbits were compared somewhere on the way in: it passes the dock as long after that as it did then. So it does the
            // undock, but for a pushed station, which by then has gained or lost what its other lap makes over the time docked.
            double passUT = read.Match.PassUT + (recordedUT - read.Candidate.UT);
            if (recordedUT > read.Candidate.UT)
            {
                double gained = read.Match.BiasSeconds - StationOriginLock.BiasWhenLeft(
                    read, recordedUT, request.Tree, request.MemberWindowByIndex, source);
                if (Math.Abs(gained) >= StationUndock.LeastPushedSeconds)
                    passUT += gained;
            }
            string dock = request.Mission.Id + "|" + recordedUT.ToString("R", CultureInfo.InvariantCulture);
            // Round the Sun it is flown to like a planet, whatever its orbit.
            if (request.Bodies is ITourBodies known && known.Find(read.Meeting.BodyName) is TourBody around && around.Parent == null)
            {
                if (!live.Found || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                        live.Elements, around.Mu, out BallisticExtrapolator.TwoBodyOrbit orbit) || !orbit.IsElliptic)
                    return "the orbit of one round the Sun cannot be read";
                TourStation station = Steady(request.Mission.Id + "|" + read.Candidate.StationPid.ToString(CultureInfo.InvariantCulture),
                    TourStation.RoundTheRoot(read.Candidate.StationPid, around.Name, orbit,
                        StationOrbitMatch.RefinePassUT(orbit, read.Meeting.Inertial, read.Match.PassUT) - read.Meeting.UT, read.Meeting.UT, read.Meeting.Inertial), live);
                ties.Add(new TourTie
                {
                    Body = around.Name, RecordedUT = recordedUT, Undocks = undocks,
                    Station = TryShipAtADock(request, source, around.Name, recordedUT, out StationMeetingPoint ship)
                        ? station.SeenAt(ship.UT, ship.Inertial) : station,
                });
                return null;
            }
            StationLap lap = live.Found && planet.HasValue ? StationLap.TryRead(live.Elements, planet.Value, passUT) : null;
            if (lap == null || lap.MissShare > StationLap.MaxMissShare)
                return "no turn of the flight follows the orbit of one";
            ties.Add(new TourTie
            {
                Body = read.Meeting.BodyName, RecordedUT = recordedUT, Undocks = undocks,
                Station = Steady(dock,
                    new TourStation(read.Candidate.StationPid, lap, read.Match.PeriodSeconds, passUT, live.Elements), live),
            });
            return null;
        }

        // Where the ship was as it docked or undocked, which is where the station was: by a recording that ends then, that of the
        // docked pair at an undock, else by one that begins then.
        private static bool TryShipAtADock(in LaunchPlanRequest request, IStationGeometrySource source, string body, double recordedUT, out StationMeetingPoint at)
        {
            var members = new List<int>(request.MemberWindowByIndex.Keys);
            members.Sort();
            foreach (bool ends in new[] { true, false })
                foreach (int index in members)
                {
                    if (index < 0 || index >= request.Committed.Count || request.Committed[index] == null || request.Committed[index].IsDebris)
                        continue;
                    GhostPlaybackLogic.LoopUnit.MemberWindow flown = request.MemberWindowByIndex[index];
                    if (Math.Abs((ends ? flown.EndUT : flown.StartUT) - recordedUT) <= AtADockSeconds
                        && StationMeetingPointMath.TryShipAt(request.Committed[index], recordedUT, source.BodyRotationOf, out at) && at.BodyName == body)
                        return true;
                }
            at = default;
            return false;
        }

        private const double AtADockSeconds = 0.5;

        // The orbit of a ship that is loaded trembles, and a search is seconds of work: the last reading is kept while the new
        // one says the same of where it is at the time it is read. On rails it no longer trembles, and a lap a little longer
        // grows over the years to the launches found, so there both must agree that far ahead too.
        private static TourStation Steady(string dock, TourStation read, in StationLiveOrbit live)
        {
            if (tourStations.TryGetValue(dock, out TourStation known) && known.SameAs(read, live.Elements.epoch, SamePlaceMetres)
                && (!live.Packed || known.SameAs(read, live.Elements.epoch + YearsAhead, SamePlaceMetres)))
                return known;
            if (tourStations.Count >= MaxToursKept)
                tourStations.Clear();
            return tourStations[dock] = read;
        }

        // For a station round the Sun. What is left of this is how far beside the real one a ship leaves it.
        private const double SamePlaceMetres = 1000.0;

        // What the last stretch before each dock is drawn against.
        private static LoopStationApproachPlan ApproachesOfTheTour(in LaunchPlanRequest request, LaunchPlan launch)
        {
            LoopStationApproachPlan first = ApproachesAt(launch.TourDocks, request, launch.TourDocksBesideFromUT);
            MissionTrip leaves = request.OriginRead ? request.Trip : request.ReadTrip?.FromFirstStation();
            return leaves == null || !leaves.StartFocus.IsSet ? first
                : AddStartStation(first, leaves, false, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
        }

        private static LoopStationApproachPlan ApproachesAt(
            List<StationLockResult> docks, in LaunchPlanRequest request, List<double> besideFromUT = null)
        {
            var plans = new List<LoopStationApproachPlan>();
            for (int i = 0; docks != null && i < docks.Count; i++)
            {
                LoopStationApproachPlan next = LaterApproach(
                    docks[i], i + 1, null, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                if (next == null)
                    continue;
                GuideOntoTheStation(next, docks[i], request, besideFromUT?[i] ?? double.NaN);
                plans.Add(next);
                // Each dock back there is in place as the first one is, whatever is flown and waited for between them.
                if (docks.FindIndex(d => d.Candidate.StationPid == docks[i].Candidate.StationPid) == i)
                    for (LoopStationApproachPlan back = AddDocksBack(null, docks[i], next.DockUT, request, null, i + 1); back != null; back = back.Next)
                        if (!docks.Exists(d => Math.Abs(d.Dock.UT - back.DockUT) < StationOriginLock.UndockMatchSeconds))
                            plans.Add(back);
            }
            // The readers go through them in the order they are flown.
            plans.Sort((a, b) => a.DockUT.CompareTo(b.DockUT));
            for (int i = 0; i < plans.Count; i++)
                plans[i].Next = i + 1 < plans.Count ? plans[i + 1] : null;
            return plans.Count > 0 ? plans[0] : null;
        }
    }
}
