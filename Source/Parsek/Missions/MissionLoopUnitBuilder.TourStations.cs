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
            if (request.LeavesDockedTimeOut)
                return "docked time is left out";
            var source = request.Bodies as IStationGeometrySource;
            string why = null;
            if (source != null && TryReadStartStation(request, source, out StationLockResult start))
                why = AddTie(request, source, start, start.Candidate.UT, ties);
            else if (request.OriginRead)
                why = "the one it leaves cannot be read";
            if (why != null)
                return why;
            bool found = ties.Count > 0 || request.StationLock.HaveCandidate && StationLoopCancel.IsGroundMeeting(request.StationLock.Candidate);
            foreach (StationLockFocus dock in StationsAsFlown.DocksOf(
                         request.ReadTrip ?? request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed))
            {
                if (source == null)
                    return "no live orbits to read";
                StationLockResult read = StationOriginLock.ReadDock(
                    dock, "the dock did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed, source);
                found = true;
                // The ground of a base is in place at every landing already.
                if (read.HaveMeeting && StationLoopCancel.IsGroundMeeting(read.Candidate))
                    continue;
                if (!read.HaveMeeting)
                    return "a dock is not read: " + read.Reason;
                why = AddTie(request, source, read, dock.DockUT, ties);
                if (why != null)
                    return why;
                docks.Add(read);
                // Between the two the ship goes round with it, so neither may move against the other.
                double undockUT = (request.ReadTrip ?? request.Trip)?.StopAt(dock.DockUT)?.UndockUT ?? double.NaN;
                TourTie met = ties[ties.Count - 1];
                if (undockUT > met.RecordedUT && undockUT < request.SpanEndUT)
                    ties.Add(new TourTie { Body = met.Body, RecordedUT = undockUT, Station = met.Station });
            }
            return found || !(request.HasDestinationStation || request.StationLock.HaveCandidate) ? null : "no dock was found";
        }

        // One station, at the recorded instant it was read at.
        private static string AddTie(
            in LaunchPlanRequest request, IStationGeometrySource source, in StationLockResult read, double knownByUT, List<TourTie> ties)
        {
            if (read.Match.Class != StationOrbitClass.Match)
                return "one is " + read.Match.Class;
            StationLiveOrbit live = source.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = source.BodyRotationOf(read.Meeting.BodyName);
            StationLap lap = live.Found && planet.HasValue ? StationLap.TryRead(live.Elements, planet.Value, read.Match.PassUT) : null;
            if (lap == null || lap.MissShare > StationLap.MaxMissShare)
                return "no turn of the flight follows the orbit of one";
            ties.Add(new TourTie
            {
                Body = read.Meeting.BodyName, RecordedUT = read.Candidate.UT,
                Station = Steady(request.Mission.Id + "|" + knownByUT.ToString("R", CultureInfo.InvariantCulture),
                    new TourStation(read.Candidate.StationPid, lap, read.Match.PeriodSeconds, read.Match.PassUT), request.ReferenceUT),
            });
            return null;
        }

        // The orbit of a ship that is loaded trembles, and a search is seconds of work: the last reading is kept while the new
        // one says the same.
        private static TourStation Steady(string dock, TourStation read, double referenceUT)
        {
            if (tourStations.TryGetValue(dock, out TourStation known) && known.SameAs(read, referenceUT))
                return known;
            if (tourStations.Count >= MaxToursKept)
                tourStations.Clear();
            return tourStations[dock] = read;
        }

        // What the last stretch before each dock is drawn against.
        private static LoopStationApproachPlan ApproachesOfTheTour(in LaunchPlanRequest request, LaunchPlan launch)
        {
            LoopStationApproachPlan first = null, last = null;
            for (int i = 0; launch.TourDocks != null && i < launch.TourDocks.Count; i++)
            {
                LoopStationApproachPlan next = AddLaterApproach(
                    null, launch.TourDocks[i], request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                if (next == null)
                    continue;
                GuideOntoTheStation(next, launch.TourDocks[i], request);
                first = first ?? next;
                if (last != null)
                    last.Next = next;
                last = next;
            }
            MissionTrip leaves = request.OriginRead ? request.Trip : request.ReadTrip?.FromFirstStation();
            return leaves == null || !leaves.StartFocus.IsSet ? first
                : AddStartStation(first, leaves, false, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
        }
    }
}
