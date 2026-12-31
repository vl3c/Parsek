using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        // The same by the flight without its stations: what a loop or a route has flown so far.
        private static readonly Dictionary<ulong, KeyValuePair<ulong, TourLaunches>> toursFlown = new Dictionary<ulong, KeyValuePair<ulong, TourLaunches>>();

        /// <summary>
        /// Times and draws the launches of a tour: every part near a planet turned as a whole, the arcs round the Sun aimed
        /// anew. Not for a flight from one planet to another and no further, unless a weak pass is left out of it, it flew an open path between
        /// them, meets a station round the Sun, or passes a moon on its way out and all fits at its end; and not for one that meets a station it cannot be timed to
        /// (<see cref="ReadTourStations"/>).
        /// </summary>
        internal static string TimeByTour(in LaunchPlanRequest request, LaunchPlan launch) => TimeByTour(request, launch, TourKind.PastPlanets);

        /// <summary>The same for a flight straight to one planet that no method for such flights could read: one with a burn of
        /// its own soon after the edge, or cut into recordings of several ships.</summary>
        internal static string TimeDirectByTour(in LaunchPlanRequest request, LaunchPlan launch) => TimeByTour(request, launch, TourKind.Direct);

        /// <summary>The same for a flight that never leaves its planet and waits somewhere for longer than a launch needs, as between two
        /// flights of one ship: what was flown before that wait and what came after it are each turned and timed for
        /// themselves (route-and-loop-rules.md, "long-wait").</summary>
        internal static string TimeByLongWait(in LaunchPlanRequest request, LaunchPlan launch)
            => !request.Settings.ShortensLongWaits ? LaunchRefusals.NoLongWait
                // The player asked for several ships at a time: a long wait makes none of them come later.
                : !request.Mission.IsRouteOwned && !IsUntouchedInterval(request.Mission) && request.Mission.LoopIntervalSeconds < request.SpanEndUT - request.SpanStartUT
                    ? LaunchRefusals.LaunchesWhileOneIsUnderWay
                : TimeByTour(request, launch, TourKind.LongWait);

        private enum TourKind { PastPlanets, Direct, LongWait }

        // A pushed station that no turn of the way follows leaves the flight to a method that knows nothing of its docks, or to none.
        // Whether it is a tour with its stations as recorded.
        private static bool IsATourByItsRecordedStations(
            in LaunchPlanRequest request, LaunchPlan launch, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            if (launch.TourDocks != null || launch.Method != null && launch.Method != WholePeriods && launch.Method != BetweenPlanets
                || !(request.Bodies is StationsAsFlown pushed) || !pushed.MeetsAPushedOne)
                return false;
            LaunchPlanRequest recorded = request;
            recorded.Bodies = StationsAsFlown.AllAsLeft(
                request.Mission, request.Tree, request.Trip, request.ReadTrip, windows, request.Committed, request.Bodies);
            return TimeByTour(recorded, new LaunchPlan { CadenceSeconds = request.CadenceSeconds }) == null;
        }

        private static string TimeByTour(in LaunchPlanRequest request, LaunchPlan launch, TourKind kind)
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
            MissionThroughLineView ships = MissionThroughLineBuilder.Build(request.Structure);
            MissionTour Read(in LaunchPlanRequest of, bool keepsFarBurns, bool meetsMoonsBesideTheGround, bool lapsAsFlown, SpeedLimits limits, bool waitsAtAMoonOfHome, out string why)
                => kind == TourKind.LongWait ? MissionTour.ReadAtHome(ships, of.Committed, of.MemberWindowByIndex, of.Bodies as ITourBodies, of.SpanStartUT, of.SpanEndUT, out why, stations,
                        RotationsOf(of), lapsAsFlown, limits)
                : MissionTour.Read(ships, of.Committed, of.MemberWindowByIndex, of.Bodies as ITourBodies, of.SpanStartUT, of.SpanEndUT, out why, stations,
                    RotationsOf(of),
                    keepsFarBurns, meetsMoonsBesideTheGround, lapsAsFlown, limits, waitsAtAMoonOfHome, of.Settings.FliesWithTheShipThatGoesOn);
            MissionTour tour = Read(request, request.Settings.KeepsFarBurns, request.Settings.MeetsMoonsBesideTheGround, request.Settings.CountsLapsAsFlown, request.Limits, request.Settings.WaitsAtAMoonOfHome, out string reason);
            if (tour == null)
                return reason;
            if (kind != TourKind.LongWait && (tour.ChangedSince106 || tour.Parted.Any(ship => ship.ChangedSince106)) && request.Mission.LoopRules107FromUT > request.ReferenceUT)
                tour.AsOf106 = Read(request, false, false, false, default, false, out _);
            if (tour.Parted.Count > 0 && request.Settings.OneShipAtATime)
                // A supply route is one ship's; its other readers know no more than that one.
                return MissionTour.ReasonTwoShips;
            if (kind == TourKind.PastPlanets && tour.Plan.IsDirect && tour.Plan.LeftOut.Count == 0 && !tour.Plan.FliesAnOpenArc && !tour.Plan.MeetsAStationRoundTheRoot && tour.Plan.WayThere == null
                && !(tour.Plan.PassesAMoonAtHome && tour.Plan.OneTimeSuitsTheArrival(tour.Bodies)))
                return LaunchRefusals.Direct;
            // Its two stations near home are found in place by one burn between them, with a docked wait of hours and not of weeks.
            if (kind == TourKind.PastPlanets && tour.Plan.WayThere?.WaitsAtEachStop == true)
            {
                var between = new LaunchPlan { CadenceSeconds = request.CadenceSeconds };
                if (TimeBetweenPlanets(request, between) == null && between.ReaimSchedule?.MoonLaunch?.Climb?.Moon != null)
                    return LaunchRefusals.Direct;
            }
            TourLaunches launches = request.Mission.FurtherShipOf.Flight ?? LaunchesOf(
                tour, request.Mission, request.ReferenceUT, request.Bodies is ILaunchClock clock ? clock.NowUT : double.NaN, !request.Settings.CountsFromItsAnchor,
                request.Settings.UntouchedFliesOneShip, request.Settings.FinishesOneShip);
            // Its next launch is no search. A flight that has none, or none that reaches its moon, is left to the other methods.
            if (kind == TourKind.LongWait && (launches.Count > 0 || launches.Step()) && (launches.Count == 0 || launches[0].Aim.CornerDeg == TourSearch.OutOfReachDeg))
                return LaunchRefusals.NoLaunchPastTheWait;
            launch.RelaunchSchedule = new MissionRelaunchSchedule(
                launches.Ships > 1 ? new TourShipLaunches(tour, launches, request.Mission.FurtherShipOf.Ship) : (ISearchedLaunches)launches,
                request.ReferenceUT, request.Mission.Name);
            launch.RelaunchSchedule.StationsMet = StationsMetBy(request, docks);
            // Nothing is flown before the first launch is found; the schedule says when that is.
            launch.PhaseAnchorUT = request.ReferenceUT;
            launch.TourDocks = stations.Count > 0 ? docks : null;
            launch.TourDocksBesideFromUT = docks.ConvertAll(dock => tour.Plan.BesideFromUT(dock.Candidate.StationPid, dock.Candidate.UT));
            launch.OverlapCadenceSeconds = launch.CadenceSeconds;
            launch.MemberWindows = DrawnOf(tour, request.MemberIndices, request.SpanStartUT);
            launch.SpanEndUT = tour.Plan.EndUT;
            for (int i = 0; i < tour.Parted.Count; i++)
            {
                MissionTour ship = tour.Parted[i];
                launch.Parted = launch.Parted ?? new List<LaunchPlan.PartedShip>();
                var members = new List<int>(ship.Members);
                launch.Parted.Add(new LaunchPlan.PartedShip
                {
                    MemberIndices = members.ToArray(), MemberWindows = DrawnOf(ship, members, ship.Plan.StartUT),
                    SpanStartUT = ship.Plan.StartUT, SpanEndUT = ship.Plan.EndUT,
                    RelaunchSchedule = new MissionRelaunchSchedule(launches.OfParted(i), request.ReferenceUT,
                        request.Mission.Name + " ship=" + (i + 2).ToString(CultureInfo.InvariantCulture), logsWhatOthersFound: true),
                });
            }
            if (!SuppressLogging)
                LogTour(request, tour);
            return null;
        }

        private static Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> RotationsOf(in LaunchPlanRequest request)
            => request.Bodies is IStationGeometrySource geometry ? geometry.BodyRotationOf : (Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?>)null;

        private static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> DrawnOf(MissionTour tour, IReadOnlyList<int> members, double spanStartUT)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            foreach (int index in members)
                windows[index] = tour.TryGetWindow(index, out double from, out double until)
                    ? new GhostPlaybackLogic.LoopUnit.MemberWindow(from, until)
                    // Nothing of it is drawn: over before the run starts.
                    : new GhostPlaybackLogic.LoopUnit.MemberWindow(spanStartUT - 1.0, spanStartUT - 1.0);
            return windows;
        }

        // The units of the ships that part from the flight of `first`, which is left without their recordings. The run a loop
        // finishes on its earlier timing is flown by all of them on that one clock.
        private static void AddPartedUnits(LaunchPlan launch, int firstOwner, in UnitTiming timing, in SpeedLimits limits,
            Dictionary<int, HashSet<uint>> hiddenPartPids, out GhostPlaybackLogic.LoopUnit[] units)
        {
            units = null;
            if (launch.Parted == null)
                return;
            var made = new List<GhostPlaybackLogic.LoopUnit>();
            foreach (LaunchPlan.PartedShip ship in launch.Parted)
            {
                int owner = ship.MemberIndices[0];
                double renderEndUT = ship.SpanEndUT;
                foreach (int index in ship.MemberIndices)
                {
                    if (ship.MemberWindows[index].StartUT < ship.MemberWindows[owner].StartUT && ship.MemberWindows[index].EndUT > ship.SpanStartUT)
                        owner = index;
                    renderEndUT = Math.Max(renderEndUT, ship.MemberWindows[index].EndUT);
                }
                made.Add(new GhostPlaybackLogic.LoopUnit(
                    owner, ship.MemberIndices, ship.SpanStartUT, ship.SpanEndUT, launch.CadenceSeconds, launch.PhaseAnchorUT,
                    launch.OverlapCadenceSeconds, ship.MemberWindows, ship.RelaunchSchedule, null, null,
                    renderSpanEndUT: renderEndUT, memberHiddenPartPids: hiddenPartPids,
                    earlierRun: timing.EarlierRun?.WithRowsOf(owner, ship.MemberIndices, firstOwner), limits: limits).WithRowsOf(owner, ship.MemberIndices, firstOwner));
            }
            units = made.ToArray();
        }

        // An interval nobody set asks for nothing: a ship leaves in every window, also while one is under way. 1.0.6 read the seconds a
        // mission is made with as asked for, which is one ship at a time; a loop that ran so then finishes that ship's run first
        // (`finishesOneShip`). A flight of one ship either way keeps those seconds, and with them the search 1.0.6 had.
        private static TourLaunches LaunchesOf(MissionTour tour, Mission mission, double referenceUT, double nowUT, bool oneShip, bool untouchedAsksForNothing,
            bool finishesOneShip)
        {
            double asked = mission.LoopTimeUnit == LoopTimeUnit.Auto ? 0.0 : mission.LoopIntervalSeconds;
            // A route counts its interval in runs of the recorded length.
            if (mission.IsRouteOwned && tour.Plan.WayOn != null && asked >= tour.Plan.EndUT - tour.Plan.StartUT)
                asked *= 1.0 - tour.Plan.WayThere.Stay.MostCutSeconds / (tour.Plan.EndUT - tour.Plan.StartUT);
            double spacing = untouchedAsksForNothing && IsUntouchedInterval(mission) && TourLaunches.SendsSeveral(tour) ? 0.0 : asked;
            bool handsOver = tour.AsOf106 != null || finishesOneShip && spacing != asked && mission.LoopRules107FromUT > referenceUT;
            ulong Of(ulong flight)
            {
                ulong of = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(flight, referenceUT), spacing), oneShip ? 1 : 0);
                return handsOver ? ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(of, mission.LoopRules107FromUT), asked) : of;
            }
            ulong digest = Of(tour.Digest);
            // Launches searched from the start are the same for every loop and route of this flight.
            TourLaunches Fresh() => tourLaunches.TryGetValue(digest, out TourLaunches known) ? known : Keep(tourLaunches, digest,
                !handsOver ? new TourLaunches(tour, referenceUT, spacing, oneShip)
                    // Its run under way is finished as it left.
                    : TourLaunches.HandedOver(tour, referenceUT, spacing, oneShip, new TourLaunches(tour.AsOf106 ?? tour, referenceUT, asked, oneShip), mission.LoopRules107FromUT));
            if (tour.StationsDigest == 0UL)
                return Fresh();
            // A station that was pushed moves the launches to come, and none that has left.
            ulong flown = ReaimWindowDigest.Mix(Of(tour.DigestWithoutStations), mission.Id);
            if (!toursFlown.TryGetValue(flown, out KeyValuePair<ulong, TourLaunches> last))
                last = new KeyValuePair<ulong, TourLaunches>(digest, Fresh());
            else if (last.Key == digest)
                return last.Value;
            else
                last = new KeyValuePair<ulong, TourLaunches>(digest, new TourLaunches(tour, referenceUT, spacing, oneShip, last.Value, nowUT));
            return Keep(toursFlown, flown, last).Value;
        }

        private static T Keep<T>(Dictionary<ulong, T> all, ulong key, T one)
        {
            if (all.Count >= MaxToursKept && !all.ContainsKey(key))
                all.Clear();
            return all[key] = one;
        }

        internal static void ForgetToursForTesting()
        {
            tourLaunches.Clear();
            toursFlown.Clear();
            tourStations.Clear();
        }

        private static void LogTour(in LaunchPlanRequest request, MissionTour tour)
        {
            if (tour.Parted.Count > 0)
            {
                var ic = CultureInfo.InvariantCulture;
                for (int i = 0; i < tour.Parted.Count; i++)
                    ParsekLog.InfoRateLimited("Mission", "tour|" + request.Mission.Id + "|" + i.ToString(ic),
                        $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree.Id} ship={(i + 2).ToString(ic)} tour={WayOf(tour.Parted[i])} " +
                        $"parts={tour.Parted[i].PartsUT.ToString("F1", ic)} {BurnsOf(tour.Parted[i])}recordings={tour.Parted[i].Members.Count.ToString(ic)}", 60.0);
            }
            ParsekLog.InfoRateLimited("Mission", "tour|" + request.Mission.Id + (tour.AsOf106 != null ? "|106" : ""),
                $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree.Id} tour={WayOf(tour)} " +
                (tour.Plan.LeftOut.Count > 0 ? $"leftOut={string.Join("-", tour.Plan.LeftOut)} " : "") + BurnsOf(tour) +
                (tour.Plan.Limits.AreStock ? "" : $"limits=[{tour.Plan.Limits}] ") +
                (tour.MeetsAMoonBesideTheGround ? "moonBesideTheGround=aimed " : "") +
                (tour.MeetsAMoonOnlyPassed ? "moonOnlyPassed=aimed " : "") +
                (tour.MeetsAMoonPastTheLaunchSite ? "moonPastTheLaunchSite=aimed " : "") +
                (tour.AsOf106 != null ? $"asOf106Until={request.Mission.LoopRules107FromUT.ToString("F0", CultureInfo.InvariantCulture)} " : "") +
                $"recordings={tour.Line.Count.ToString(CultureInfo.InvariantCulture)} of {tour.Members.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"notBefore={request.ReferenceUT.ToString("F0", CultureInfo.InvariantCulture)}", 60.0);
        }

        private static string BurnsOf(MissionTour tour)
            => (tour.Plan.FarBurns.Count > 0 ? $"farBurn={string.Join("+", tour.Plan.FarBurns)} " : "") +
                (tour.Plan.BurnsNotKept.Count > 0 ? $"farBurnLeftOut=[{string.Join("; ", tour.Plan.BurnsNotKept)}] " : "");

        private static string WayOf(MissionTour tour)
        {
            var way = new List<string>();
            for (int i = 0; i < tour.Plan.Pieces.Count; i++)
            {
                TourPiece piece = tour.Plan.Pieces[i];
                TourStay stay = i > 0 ? tour.Plan.Arcs[i - 1].Stay : null;
                foreach (TourWayThere there in i == 0 ? tour.Plan.WaysThere.Reverse() : Enumerable.Empty<TourWayThere>())
                    way.Add(there.Piece.Planet + "+" + (there.Stay.IsLaps ? "laps" : (there.Stay.OnTheGround ? "stands@" : "docked@") + (there.Moon ?? there.Piece.Planet)));
                string ties = piece.Ties.Count > 0 ? "*" + piece.Ties.Count.ToString(CultureInfo.InvariantCulture) : "";
                if (stay == null)
                    way.Add(piece.Planet + ties);
                else
                    way[way.Count - 1] += (stay.IsBesideAStation ? "+docked" : stay.OnTheGround ? "+stands" : "+laps") + ties;
            }
            return string.Join("-", way);
        }
    }
}
