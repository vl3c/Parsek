using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The launches of a flight that passes other planets on the way, or flies there and back
    // (docs/dev/plans/plan-slingshot-missions.md).
    internal static partial class MissionLoopUnitBuilder
    {
        // A search is seconds of work, and every scene and the Missions window build the unit for themselves, again and
        // again: they share the launches found for the same flight, by all that decides them.
        private static readonly Dictionary<ulong, TourLaunches> tourLaunches = new Dictionary<ulong, TourLaunches>();
        private const int MaxToursKept = 64;

        /// <summary>
        /// Times and draws the launches of a tour: every part near a planet turned as a whole, the arcs round the Sun aimed
        /// anew. Not for a flight from one planet to another and no further, unless a weak pass is left out of it, it flew an open path between
        /// them, or it passes a moon on its way out and all fits at its end; and not for one that meets a station it cannot be timed to
        /// (<see cref="ReadTourStations"/>).
        /// </summary>
        internal static string TimeByTour(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (request.Settings.FollowsEarlierRules)
                return DeclineEarlierRun;
            if (request.ForceFaithful)
                return LaunchRefusals.ForcedFaithful;
            string untimed = ReadTourStations(request, out List<TourTie> stations, out List<StationLockResult> docks);
            if (untimed != null)
            {
                if (!SuppressLogging)
                    ParsekLog.VerboseRateLimited("Mission", "tour-station|" + request.Mission.Id + untimed,
                        $"MissionLoopUnit: mission='{request.Mission.Name}' its station is not timed past other planets: {untimed}", 60.0);
                return LaunchRefusals.MeetsAStation;
            }
            MissionTour tour = MissionTour.Read(MissionThroughLineBuilder.Build(request.Structure), request.Committed,
                request.MemberWindowByIndex, request.Bodies as ITourBodies, request.SpanStartUT, request.SpanEndUT, out string reason, stations);
            if (tour == null)
                return reason;
            if (tour.Plan.IsDirect && tour.Plan.LeftOut.Count == 0 && !tour.Plan.FliesAnOpenArc
                && !(tour.Plan.PassesAMoonAtHome && tour.Plan.OneTimeSuitsTheArrival(tour.Bodies)))
                return LaunchRefusals.Direct;
            launch.RelaunchSchedule = new MissionRelaunchSchedule(
                LaunchesOf(tour, request.Mission, request.ReferenceUT), request.ReferenceUT, request.Mission.Name);
            // Nothing is flown before the first launch is found; the schedule says when that is.
            launch.PhaseAnchorUT = request.ReferenceUT;
            launch.TourDocks = docks.Count > 0 ? docks : null;
            launch.OverlapCadenceSeconds = launch.CadenceSeconds;
            launch.MemberWindows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            foreach (int index in request.MemberIndices)
                launch.MemberWindows[index] = tour.TryGetWindow(index, out double from, out double until)
                    ? new GhostPlaybackLogic.LoopUnit.MemberWindow(from, until)
                    // Nothing of it is drawn: over before the run starts.
                    : new GhostPlaybackLogic.LoopUnit.MemberWindow(request.SpanStartUT - 1.0, request.SpanStartUT - 1.0);
            if (!SuppressLogging)
                LogTour(request, tour);
            return null;
        }

        private static TourLaunches LaunchesOf(MissionTour tour, Mission mission, double referenceUT)
        {
            double spacing = mission.LoopTimeUnit == LoopTimeUnit.Auto ? 0.0 : mission.LoopIntervalSeconds;
            ulong digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(tour.Digest, referenceUT), spacing);
            if (tourLaunches.TryGetValue(digest, out TourLaunches known))
                return known;
            if (tourLaunches.Count >= MaxToursKept)
                tourLaunches.Clear();
            return tourLaunches[digest] = new TourLaunches(tour, referenceUT, spacing);
        }

        internal static void ForgetToursForTesting()
        {
            tourLaunches.Clear();
            tourStations.Clear();
        }

        private static void LogTour(in LaunchPlanRequest request, MissionTour tour)
        {
            var way = new List<string>();
            for (int i = 0; i < tour.Plan.Pieces.Count; i++)
            {
                TourPiece piece = tour.Plan.Pieces[i];
                TourStay stay = i > 0 ? tour.Plan.Arcs[i - 1].Stay : null;
                string ties = piece.Ties.Count > 0 ? "*" + piece.Ties.Count.ToString(CultureInfo.InvariantCulture) : "";
                if (stay == null)
                    way.Add(piece.Planet + ties);
                else
                    way[way.Count - 1] += (stay.OnTheGround ? "+stands" : "+laps") + ties;
            }
            ParsekLog.InfoRateLimited("Mission", "tour|" + request.Mission.Id,
                $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree.Id} tour={string.Join("-", way)} " +
                (tour.Plan.LeftOut.Count > 0 ? $"leftOut={string.Join("-", tour.Plan.LeftOut)} " : "") +
                $"recordings={tour.Line.Count.ToString(CultureInfo.InvariantCulture)} of {request.MemberIndices.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"notBefore={request.ReferenceUT.ToString("F0", CultureInfo.InvariantCulture)}", 60.0);
        }
    }
}
