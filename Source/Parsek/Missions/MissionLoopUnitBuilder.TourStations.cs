using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The stations a flight past other planets docks with (docs/dev/plans/plan-slingshot-missions.md, "Docks"): each is a
    // thing the part of the flight near its planet has to find in place, like the ground of a landing.
    internal static partial class MissionLoopUnitBuilder
    {
        private static readonly Dictionary<string, TourStation> tourStations = new Dictionary<string, TourStation>(StringComparer.Ordinal);

        /// <summary>
        /// Reads the stations the flight docks with round the planets it comes to: when each is back at its dock, and the
        /// readings its last stretch is drawn by. Returns why not, when it meets one a launch cannot be timed to: where it starts,
        /// on the ground, moved (a supply route holds then), on an orbit no turn of the way in follows. Null when all is well.
        /// </summary>
        private static string ReadTourStations(in LaunchPlanRequest request, out List<TourTie> ties, out List<StationLockResult> docks)
        {
            ties = new List<TourTie>();
            docks = new List<StationLockResult>();
            if (request.OriginRead)
                return "it starts at one";
            if (request.LeavesDockedTimeOut)
                return "docked time is left out";
            foreach (StationLockFocus dock in StationsAsFlown.DocksOf(
                         request.ReadTrip ?? request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed))
            {
                if (!(request.Bodies is IStationGeometrySource source))
                    return "no live orbits to read";
                StationLockResult read = StationOriginLock.ReadDock(
                    dock, "the dock did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed, source);
                if (!read.HaveMeeting || StationLoopCancel.IsGroundMeeting(read.Candidate) || read.Match.Class != StationOrbitClass.Match)
                    return "dock " + (read.HaveMeeting ? "on the ground or " + read.Match.Class : "not read: " + read.Reason);
                StationLiveOrbit live = source.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
                TrajectoryMath.BoundaryFrame.BodyRotation? planet = source.BodyRotationOf(read.Meeting.BodyName);
                StationLap lap = live.Found && planet.HasValue
                    ? StationLap.TryRead(live.Elements, planet.Value, read.Match.PassUT, aboutThePole: true) : null;
                if (lap == null || lap.MissShare > StationLap.MaxMissShare)
                    return "no turn of the way in follows its orbit";
                TourStation station = Steady(request.Mission.Id + "|" + dock.DockUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    new TourStation(read.Candidate.StationPid, lap, read.Match.PeriodSeconds, read.Match.PassUT), request.ReferenceUT);
                docks.Add(read);
                ties.Add(new TourTie { Body = read.Meeting.BodyName, RecordedUT = read.Candidate.UT, Station = station });
                // Between the two the ship goes round with it, so neither may move against the other.
                double undockUT = (request.ReadTrip ?? request.Trip)?.StopAt(dock.DockUT)?.UndockUT ?? double.NaN;
                if (undockUT > read.Candidate.UT && undockUT < request.SpanEndUT)
                    ties.Add(new TourTie { Body = read.Meeting.BodyName, RecordedUT = undockUT, Station = station });
            }
            return docks.Count > 0 || !(request.HasDestinationStation || request.StationLock.HaveCandidate) ? null : "no dock was found";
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
            return first;
        }
    }
}
