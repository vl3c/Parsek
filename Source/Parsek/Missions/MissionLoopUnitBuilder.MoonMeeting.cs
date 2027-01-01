using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight from a planet to a station round one of its own moons, launched for every pass of the station
    // that can be flown, the rest waited out in the low orbit the ship flew first (MoonMeeting).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The launches such a mission can be taken on, or null with <paramref name="refusal"/> and its
        /// <paramref name="reason"/> in words. A flight to several moons whose stations time it meets every one of
        /// them; <paramref name="next"/> is the reading of the one it flies on to, and <paramref name="further"/> of any after that. Pure apart from the reads of the bodies and the station.
        /// </summary>
        internal static LowOrbitMeeting ReadMoonMeeting(
            in LaunchPlanRequest request, out MoonTrip trip, out PhaseConstraint station, out StationLockResult next, out string refusal,
            out string reason, out List<StationLockResult> further)
        {
            further = new List<StationLockResult>();
            trip = default;
            next = default;
            station = default;
            if (!TryReadStationEnds(request, out List<StationEnd> stations, out refusal, out reason))
                return null;
            string noStation = reason;
            List<Recording> riders = CollectLoopRiders(request);
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            List<MoonTrip.Piece> pieces = MoonTripPieces.DrawnPieces(request.MemberWindowByIndex, request.Committed, riders);
            if (!MoonTrip.TryRead(pieces, GroundOf(pieces, request.Committed), request.Bodies, out trip, out reason))
                return null;
            // A planet met from a station round the Sun needs a new path every time (TimeByTour), not a wait for the same line-up.
            reason = "the station goes round the Sun";
            if (!GoesRoundABody(trip.PlanetName, request.Bodies))
                return null;
            if (stations.Count == 0)
            {
                refusal = LaunchRefusals.NoDestinationStation;
                reason = noStation;
                return ReadMeetingOfTwoGrounds(request, trip, pieces, riders, out station, ref refusal, ref reason);
            }
            string moonName = trip.MoonName, planetName = trip.PlanetName;
            // The stations of a flight to several moons are met together by its one arrival (MoonTour.Stations.cs).
            bool several = trip.VisitsSeveralMoons;
            List<MoonTour.StationStop> stops = null;
            if (several)
            {
                refusal = LaunchRefusals.NoDestinationStation;
                reason = "a flight to several moons that docks with no station is timed by them";
                if (!request.Settings.UsesTripStations || !stations.Exists(e => e.IsDestination)
                    || !ReadTourStations(request, out stops, out next, out refusal, out reason))
                    return null;
                if (!trip.TouchesPlanet)
                    return ReadMeetingBetweenMoons(request, trip, pieces, riders, stations, stops, out station, out refusal, out reason);
            }
            else
                AddNextStation(request, stations, out next);
            if (!several && trip.ComesBackToTheMoon && TryReadRoundTripEnds(
                    trip, stations, request.Trip, out StationEnd dock, out StationEnd leaves, out StationEnd comesTo))
            {
                station = dock.Timing;
                next = comesTo?.Lock ?? default;
                return ReadMoonRoundTrip(request, trip, pieces, dock, leaves, comesTo, riders, out refusal, out reason);
            }
            StationEnd met = stations.Find(e => several ? e.IsDestination : e.Lock.Meeting.BodyName == moonName);
            int backThere = several || met == null ? 0 : LeaveOutDocksBackAt(met, trip, stations, request.Trip);
            if (!several && StopsUntimed(request, stations, backThere))
            {
                AddFurtherStations(request, stations, ref next, further);
                met = met ?? stations.Find(e => e.Lock.Meeting.BodyName == moonName);
                backThere = met == null ? 0 : LeaveOutDocksBackAt(met, trip, stations, request.Trip);
                List<StationEnd> timed = stations;
                further.RemoveAll(f => !timed.Exists(e => e.Lock.Meeting.UT == f.Meeting.UT));
            }
            else if (!several && next.HaveMeeting)
            {
                // The dock back at the start station of a flight by more than one other: read with the start already.
                foreach (StationEnd end in stations)
                    if (!end.IsStart && end.Lock.Meeting.UT > next.Meeting.UT + StationOriginLock.UndockMatchSeconds)
                        further.Add(end.Lock);
            }
            // One that only comes back to the station it left docks there last: that dock is met, and drawn against the real one, like any other.
            else if (!several && met != null && !met.IsStart
                && stations.Find(e => !e.IsStart && e != met && e.Lock.Meeting.UT > met.Lock.Meeting.UT + StationOriginLock.UndockMatchSeconds) is StationEnd home)
                next = home.Lock;
            // Each way is tied to the planet where the flight touches it: at a station of its own, or on its ground.
            double outUT = trip.CrossingUTs[0], homeUT = trip.HomeUT;
            // Of two stations of the planet on one way (StationHop) these are the ones next to the moon.
            List<StationEnd> before = AtThePlanet(stations, planetName, ut => ut < outUT), after = AtThePlanet(stations, planetName, ut => ut > homeUT);
            StationEnd from = before.Count > 0 ? before[before.Count - 1] : null, back = after.Count > 0 ? after[0] : null;
            StationEnd firstOut = !several && before.Count > 1 ? before[0] : null, lastHome = !several && after.Count > 1 ? after[after.Count - 1] : null;
            // One clock at each end: a third stop on the way to or from the planet's end would need a wait of its own.
            if (!several && (before.Count > 2 || after.Count > 2 || stations.Exists(e => e != met && !before.Contains(e) && !after.Contains(e))
                || StopsUntimed(request, stations, backThere)))
            {
                reason = "the flight stops at another station on its way";
                return null;
            }
            // Only one ground can be waited for or turned with: the one of the planet between two visits is not.
            if (backThere > 0 && trip.ComesBackToTheMoon && MeetsGround(pieces, planetName, outUT, trip.LastCrossingUT, request.Committed))
            {
                reason = "the flight touches the planet's ground between two visits to the station's moon";
                return null;
            }
            // The station it docks with: the one round the moon, unless the flight only starts there.
            // One it docks with on the way there comes before both.
            StationEnd first = firstOut != null && !firstOut.IsStart ? firstOut : from != null && !from.IsStart ? from : back != null && (met == null || met.IsStart) ? back : met;
            var laterDocks = new List<MoonDock>();
            if (!several && next.HaveMeeting)
            {
                laterDocks.Add(DockAt(next.Meeting.UT));
                foreach (StationLockResult reading in further)
                    laterDocks.Add(DockAt(reading.Meeting.UT));
            }
            var ends = new MeetingEnds
            {
                Trip = trip, Pieces = pieces, Riders = riders, FirstOut = firstOut, From = from, Back = back, LastHome = lastHome, Met = several ? null : met,
                DocksBack = backThere > 0, Stops = stops, DocksAt = first == null ? MoonDock.AtTheMoon : DockAt(first.Lock.Meeting.UT), LaterDocks = laterDocks.ToArray(),
            };
            MoonMeeting meeting = MeetStations(request, ends, false, out refusal, out reason);
            if (request.Settings.KeepsEarlyBurns && MakesAnEarlyBurn(request, trip, pieces))
                meeting = AfterItsBurnIfSooner(request, trip, meeting, MeetStations(request, ends, true, out _, out _));
            if (meeting == null)
                return null;
            refusal = null;
            // What a launch is late for: a station the flight docks with, else the moon itself.
            station = first?.Timing ?? TimedByTheMoon(meeting.Moon, trip, request);
            // The part of a tour at the start station's moon turns with that station: it is drawn beside it as it stands.
            // So does every other flight from a station round its moon, on its whole laps or its passes over a ground.
            StationEnd start = stations.Find(e => e.IsStart);
            meeting.StartStation = several ? null : start?.Timing;
            meeting.StartStationAsItStands = start != null && (start == met || (start == firstOut && meeting.OutWay?.Tie.Hop?.AtTheSecond == null));
            // Back at it after the moon, the path was turned to where it stands then.
            meeting.StartStationAsItStandsFromUT = after.Find(e => start != null && MissionPeriodicity.IsSameAnchorIdentity(e.Lock.Candidate.StationPid,
                e.Lock.Candidate.StationGuid, start.Lock.Candidate.StationPid, start.Lock.Candidate.StationGuid))?.Lock.Meeting.UT ?? double.NaN;
            return meeting;

            MoonDock DockAt(double ut)
                => ut == firstOut?.Lock.Meeting.UT ? MoonDock.FirstOnTheWayOut : ut == from?.Lock.Meeting.UT ? MoonDock.WayOut
                    : ut == back?.Lock.Meeting.UT ? MoonDock.WayHome : ut == lastHome?.Lock.Meeting.UT ? MoonDock.LastOnTheWayHome : MoonDock.AtTheMoon;
        }

        // The launches of a flight that meets stations, its path turned with the moon as far as gives more of them.
        private static MoonMeeting MeetStations(
            in LaunchPlanRequest request, in MeetingEnds ends, bool keepsEarlyBurn, out string refusal, out string reason)
        {
            MoonMeeting meeting = TryMeet(request, ends, false, keepsEarlyBurn, out refusal, out reason);
            // A ship that comes straight to a station can fly there only while the moon stands about as recorded. Turned
            // with the moon to the end, it meets the station wherever it then crosses that one's orbit.
            MoonMeeting onThePath = TryMeet(request, ends, true, keepsEarlyBurn, out _, out string notTurned);
            if (ends.Back != null && !SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-on-the-path|" + request.Mission.Id + "|" + keepsEarlyBurn,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' turned with {ends.Trip.MoonName} to its station: " + (onThePath != null
                        ? $"share={onThePath.ShareOverALap():F3} against {meeting?.ShareOverALap() ?? 0.0:F3} {onThePath}" : "no, " + notTurned), 60.0);
            return onThePath != null && (meeting == null || onThePath.ShareOverALap() > meeting.ShareOverALap()) ? onThePath : meeting;
        }

        // Whether the ship makes a big burn soon after the moon, which a launch may keep.
        private static bool MakesAnEarlyBurn(in LaunchPlanRequest request, in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces)
            => !trip.VisitsSeveralMoons && MoonTurn.MakesAnEarlyBurn(
                trip, pieces, ((IMoonOrbitSource)request.Bodies).ReadBodyOrbit(trip.MoonName),
                ((IStationGeometrySource)request.Bodies).BodyRotationOf(trip.MoonName)?.GravParameter ?? double.NaN, request.Limits);

        // How many flights long the launches with and without such a burn kept are compared: a year for one home from Minmus.
        private const int BurnSpansLookedAt = 30;

        // `after`, the flight aimed after its big burn soon after the moon, where its launches come clearly closer together than
        // those of `before`, aimed on the short way to that burn. A ship that parts from another one near the burn has to be back on
        // its recorded path by then, so it can only be aimed before it. Either may be null.
        private static MoonMeeting AfterItsBurnIfSooner(in LaunchPlanRequest request, in MoonTrip trip, MoonMeeting before, MoonMeeting after)
        {
            double span = request.Span, gapAfter = GapOf(after), gapBefore = GapOf(before);
            bool sooner = after != null && (before == null || gapAfter < SoonerShare * gapBefore);
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "early-burn|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' is aimed {(sooner ? "after" : "before")} its burn soon after {trip.MoonName}: " +
                    string.Format(CultureInfo.InvariantCulture, "a launch every {0:F0} s after it, every {1:F0} s before it", gapAfter, gapBefore), 60.0);
            return sooner ? after : before;

            double GapOf(MoonMeeting meeting)
                => meeting == null ? double.PositiveInfinity : MeanGapSeconds(meeting,
                    step => meeting.TryReadLaunch(step, out LowOrbitMeeting.Launch at) ? at.LeavesAfterSeconds : double.NaN, span, BurnSpansLookedAt);
        }

        // What is timed on a flight that docks with no station: the moon.
        private static PhaseConstraint TimedByTheMoon(MoonTurn moon, in MoonTrip trip, in LaunchPlanRequest request)
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = trip.MoonName, StationLocked = true, PeriodSeconds = moon.PeriodSeconds,
                LivePhaseBiasSeconds = moon.BiasSeconds, StationToleranceSeconds = moon.ToleranceSeconds,
                PhaseOffsetSeconds = Math.Max(trip.LastCrossingUT, moon.Bends?.LastEndUT ?? double.NegativeInfinity) - request.Extraction.UT0,
            };

        // The stations of the planet the flight is at in that time, in order.
        private static List<StationEnd> AtThePlanet(List<StationEnd> stations, string planetName, Predicate<double> when)
        {
            List<StationEnd> there = stations.FindAll(e => e.Lock.Meeting.BodyName == planetName && when(e.Lock.Meeting.UT));
            there.Sort((a, b) => a.Lock.Meeting.UT.CompareTo(b.Lock.Meeting.UT));
            return there;
        }

        // Whether the flight stops at more stations than were read, but for the later docks of one visit.
        private static bool StopsUntimed(in LaunchPlanRequest request, List<StationEnd> stations, int docksBack)
            => CountStopsInSpace(request.Trip) - docksBack > stations.FindAll(e => !e.IsStart).Count;

        // The stations after `next`, the one the flight goes on to from its first, read as that one; that one itself where the
        // flight comes back to its start, which leaves it unread. The first that is not in its place ends it.
        private static void AddFurtherStations(
            in LaunchPlanRequest request, List<StationEnd> stations, ref StationLockResult next, List<StationLockResult> further)
        {
            MissionTrip trip = request.Trip;
            if (trip == null || !request.Settings.UsesTripStations || !stations.Exists(e => e.IsDestination))
                return;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            int at = next.HaveMeeting ? trip.Stops.IndexOf(trip.StopAt(FocusAfterTheFirst(request).DockUT)) : trip.DestinationIndex, read = 0;
            // A route is told the next other station: a dock back at the first one before that is read with the ones after.
            int first = trip.DestinationIndex;
            for (int i = first + 1; at >= 0 && i < trip.Stops.Count; i++)
            {
                if (i == at || i < at && !ReferenceEquals(trip.Stops[i].Station, trip.Stops[first].Station))
                    continue;
                StationLockFocus focus = trip.Stops[i].OnGround ? StationLockFocus.None : trip.FocusAt(trip.Stops[i].DockUT);
                if (!focus.IsSet)
                    continue;
                StationLockResult reading;
                bool isNext = !next.HaveMeeting;
                if (isNext)
                    ReadLaterStation(request.Mission, focus, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies, out reading);
                else
                {
                    reading = StationNextLock.Read(focus, request.Tree, windows, request.Committed, request.Bodies as IStationGeometrySource);
                    if (!request.Settings.ReadsStationsAsFlown && reading.HaveCandidate)
                    {
                        read++;
                        StationLockMemo.Remember(StationNextLock.MemoKey(request.Mission.Id, read), reading);
                        StationLoopCancel.ObserveRouteBackingNext(request.Mission, reading, request.Committed, read);
                    }
                }
                if (!reading.HaveMeeting || !StationLadder.TryBuildOriginConstraint(reading, request.Extraction.UT0, out PhaseConstraint timing))
                    break;
                if (isNext)
                    next = reading;
                else
                    further.Add(reading);
                double readUT = reading.Meeting.UT;
                if (!stations.Exists(e => e.Lock.Meeting.UT == readUT))
                    stations.Add(new StationEnd { Lock = reading, Timing = timing });
            }
            StationNextLock.Forget(request.Mission, read + 1);
        }

        // What a flight between a planet and its moon meets, and where it docks first and next.
        private struct MeetingEnds
        {
            public MoonTrip Trip;
            public List<MoonTrip.Piece> Pieces;
            public List<Recording> Riders;
            /// <summary>The stations at the planet before and after the moon, and the one round the moon; null for none. Of two on
            /// one way these are the ones next to the moon.</summary>
            public StationEnd From, Back, Met;
            /// <summary>The other one of two on the way out and on the way home; null for none.</summary>
            public StationEnd FirstOut, LastHome;
            /// <summary>The ship comes back to the station round the moon after a stay elsewhere there.</summary>
            public bool DocksBack;
            /// <summary>Of a flight to several moons; else null.</summary>
            public List<MoonTour.StationStop> Stops;
            public MoonDock DocksAt;
            public MoonDock[] LaterDocks;
            /// <summary>The flight meets no station, but the grounds of both bodies.</summary>
            public bool MeetsGroundsAlone;
            /// <summary>In a round but tilted low orbit round the planet the ship waits for its ground too.</summary>
            public bool WaitsInTiltedOrbits;
        }

        // The launches of such a flight. `onThePath`: it is turned with the moon up to the station it comes home to, for a
        // ship that goes round no orbit before it docks there; null for every other one. `keepsEarlyBurn`: as for
        // TurnBothWays.
        private static MoonMeeting TryMeet(
            in LaunchPlanRequest request, in MeetingEnds ends, bool onThePath, bool keepsEarlyBurn, out string refusal, out string reason)
        {
            var geometry = (IStationGeometrySource)request.Bodies;
            MoonTrip trip = ends.Trip;
            refusal = reason = null;
            if (onThePath && (ends.Back == null || ends.LastHome != null || ends.Stops != null))
                return null;
            MoonTurn moon = TurnBothWays(
                request, ends, geometry, out MoonWay outWay, out MoonWay homeWay, out MoonMeeting.GroundVisit ground, out refusal, out reason,
                onThePath: onThePath, keepsEarlyBurn: keepsEarlyBurn);
            if (moon == null)
                return null;
            refusal = LaunchRefusals.FliesOnBeside;
            if (!TryReadCompanions(trip, outWay, homeWay, ground, request, ends.Riders, out LowOrbitCompanions companions, out reason))
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            StationOverhead passes = null;
            if (ends.Met != null
                && (passes = PassesAtTheMoon(
                    request, ends.Met, moon, trip.MoonName, geometry, ground != null && ground.Down == null, out reason)) == null)
                return null;
            TurnIntoTheStationsOrbit(request, ends, onThePath, keepsEarlyBurn, geometry, ref moon, ref outWay, ref homeWay, ref passes);
            return MoonMeeting.TryBuild(moon, passes, trip, outWay, homeWay, out reason, companions, ends.DocksAt, ends.LaterDocks, ground);
        }

        // When the station `back` stands where the path crosses its orbit as it did, turned as far as the moon has gone round.
        // `intoOrbit`: everything flown round the planet may be turned into that orbit, where it is tilted.
        private static StationOverhead OnThePath(
            in LaunchPlanRequest request, StationEnd back, MoonTurn moon, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            IStationGeometrySource geometry, bool intoOrbit)
        {
            var withTheMoon = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = planet.BodyName, Rotates = true, RotationPeriod = moon.MeanLapSeconds,
            };
            StationOverhead passes = StationOverhead.TryBuild(
                back.Lock.Meeting, geometry.ReadStationOrbit(back.Lock.Candidate.StationPid, back.Lock.Candidate.StationGuid), withTheMoon,
                back.Timing.LivePhaseBiasSeconds, back.Timing.StationToleranceSeconds, back.Lock.LeadSeconds, out _,
                MissionPeriodicity.LateLimitSecondsFor(back.Timing), moon.MoonRadians);
            if (passes == null)
                return null;
            passes.MetWheneverItPasses = true;
            passes.LeavesAtUT = request.Trip?.Stops.Find(stop => stop.UndockUT > back.Lock.Meeting.UT)?.UndockUT ?? double.NaN;
            if (intoOrbit)
                passes.TryAllowTurnIntoOrbit();
            return passes;
        }

        // A station on a tilted orbit is off the turned path on most of its laps: the part of the flight there is turned into
        // its orbit then, and the coasts are aimed at that. The ground of a moon cannot be turned so. What was read stays
        // where that is not needed or does not work.
        private static void TurnIntoTheStationsOrbit(
            in LaunchPlanRequest request, in MeetingEnds ends, bool onThePath, bool keepsEarlyBurn, IStationGeometrySource geometry, ref MoonTurn moon, ref MoonWay outWay, ref MoonWay homeWay, ref StationOverhead passes)
        {
            MoonTrip trip = ends.Trip;
            StationEnd met = ends.Met;
            if (passes == null || trip.TouchesMoon || !passes.TryAllowTurnIntoOrbit())
                return;
            MoonTurn into = TurnBothWays(
                request, ends, geometry, out MoonWay outInto, out MoonWay homeInto, out _, out _, out string stays, passes.TiltAt, onThePath,
                keepsEarlyBurn);
            StationOverhead there = into == null ? null : PassesAtTheMoon(request, met, into, trip.MoonName, geometry, false, out stays);
            bool turns = there != null && there.TryAllowTurnIntoOrbit();
            if (turns)
            {
                moon = into;
                outWay = outInto;
                homeWay = homeInto;
                passes = there;
            }
            else
                passes = PassesAtTheMoon(request, met, moon, trip.MoonName, geometry, false, out _);
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-tilt|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' the part at {trip.MoonName} is " + (turns
                        ? "turned into the orbit of the station there" : "turned about the pole alone: " + stays) + $" [{passes}]", 60.0);
        }

        // The station the flight goes on to from the one it docks with first, when it does not come back to its start.
        // One that is not in its place is left out, and with it the flight is refused.
        private static void AddNextStation(in LaunchPlanRequest request, List<StationEnd> stations, out StationLockResult next)
        {
            next = default;
            if (!stations.Exists(e => e.IsDestination) || !request.Settings.UsesTripStations
                || !ReadLaterStation(request.Mission, FocusAfterTheFirst(request), request.Tree, request.MemberWindowByIndex, request.Committed,
                    request.Bodies, out StationLockResult reading)
                || !reading.HaveMeeting || !StationLadder.TryBuildOriginConstraint(reading, request.Extraction.UT0, out PhaseConstraint timing))
                return;
            next = reading;
            // A loop goes on from its first station also back to the one it left, which was read with the start. 1.0.6 took that
            // one twice and had no count left for the station after it.
            if (request.Settings.FollowsTimingOf106 || !stations.Exists(e => e.Lock.Meeting.UT == reading.Meeting.UT))
                stations.Add(new StationEnd { Lock = reading, Timing = timing });
        }

        // The one station of the planet a flight from its moon and back docks with, and the ones round the moon it starts at
        // and comes back to, null for none. False for a flight that stops at any other.
        private static bool TryReadRoundTripEnds(
            in MoonTrip trip, List<StationEnd> stations, MissionTrip flown, out StationEnd dock, out StationEnd leaves, out StationEnd comesTo)
        {
            string planetName = trip.PlanetName, moonName = trip.MoonName;
            double leavesUT = trip.CrossingUTs[0], backUT = trip.LastCrossingUT;
            dock = stations.Find(e => !e.IsStart && e.Lock.Meeting.BodyName == planetName);
            StationEnd from = leaves = stations.Find(e => e.IsStart && e.Lock.Meeting.BodyName == moonName && e.Lock.Meeting.UT < leavesUT);
            StationEnd to = comesTo = stations.Find(e => !e.IsStart && e.Lock.Meeting.BodyName == moonName && e.Lock.Meeting.UT > backUT);
            StationEnd at = dock;
            return dock != null && stations.TrueForAll(e => e == at || e == from || e == to) && CountStopsInSpace(flown) <= (to != null ? 2 : 1);
        }

        // The stations the flight docks with, starts at or comes back to; none, with the reason, for a flight that meets none.
        private static bool TryReadStationEnds(
            in LaunchPlanRequest request, out List<StationEnd> stations, out string refusal, out string reason)
        {
            stations = new List<StationEnd>();
            refusal = LaunchRefusals.NoDestinationStation;
            reason = "the flight meets no station in orbit";
            if (request.Extraction.Support != Support.Supported || !(request.Bodies is IMoonOrbitSource)
                || !(request.Bodies is IStationGeometrySource))
                return false;
            // A route to a base has no station of its own to dock with: the one read is the one it starts at.
            bool locksItsStart = request.Trip != null && request.Trip.StartFocus.IsSet && !request.HasDestinationStation
                && request.StationLock.HaveCandidate
                && request.StationLock.Candidate.StationPid == request.Trip.StartFocus.StationPid;
            if (!locksItsStart && TryFindStation(request.Extraction, request.StationLock, out PhaseConstraint destination))
            {
                refusal = LaunchRefusals.StationNotLocked;
                reason = "the station is not locked";
                if (request.StationLock.State != StationLockState.Locked || !request.StationLock.HaveMeeting)
                    return false;
                stations.Add(new StationEnd { Lock = request.StationLock, Timing = destination, IsDestination = true });
            }
            else if (!locksItsStart && request.StationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(request.StationLock.Candidate))
                return false;
            return TryAddStartStation(request, stations, ref refusal, ref reason);
        }

        // The flight turned to the moon, with its ways out and home where it touches the planet: from and to a station
        // round it, or its ground. Null with the reason when one of them cannot be flown. `keepsEarlyBurn`: a big burn soon after
        // the moon stays, and the coast after it is aimed.
        private static MoonTurn TurnBothWays(
            in LaunchPlanRequest request, in MeetingEnds ends, IStationGeometrySource geometry, out MoonWay outWay, out MoonWay homeWay,
            out MoonMeeting.GroundVisit ground, out string refusal, out string reason, Func<double, double, TrajectoryMath.AxisTurn?> tilt = null,
            bool onThePath = false, bool keepsEarlyBurn = false)
        {
            MoonTrip trip = ends.Trip;
            List<MoonTrip.Piece> pieces = ends.Pieces;
            StationEnd from = ends.From, back = ends.Back, met = ends.Met;
            IReadOnlyList<MoonTour.StationStop> stops = ends.Stops;
            outWay = homeWay = null;
            ground = null;
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            string planetName = trip.PlanetName;
            IBodyInfo bodies = request.Bodies;
            double outUT = trip.CrossingUTs[0], homeUT = trip.HomeUT;
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(planetName);
            if (!planet.HasValue)
            {
                reason = "the planet's turning is not known";
                return null;
            }
            uint goesOut = trip.ShipCrossings[0].Ship, comesHome = trip.ShipCrossings[trip.ShipCrossings.Length - 1].Ship;
            if (!TryReadPlanetTies(request, ends, geometry, planet.Value, goesOut, comesHome, out PlanetTie? outEnd, out PlanetTie? homeEnd, out refusal, out reason))
                return null;
            bool leaves = outEnd.HasValue, lands = homeEnd.HasValue;
            PlanetTie outTie = outEnd.GetValueOrDefault(), homeTie = homeEnd.GetValueOrDefault();
            LowOrbitWait outOrbit = !leaves ? null : LowOrbitWait.TryFind(
                pieces, goesOut, planet.Value, outUT, out _, from?.Lock.Meeting.UT ?? double.NegativeInfinity);
            LowOrbitWait homeOrbit = !lands ? null : LowOrbitWait.TryFind(
                pieces, comesHome, planet.Value,
                back?.Lock.Meeting.UT ?? double.PositiveInfinity, out _, homeUT);
            if (ends.WaitsInTiltedOrbits)
            {
                LowOrbitWait tiltedOut = leaves && outOrbit == null && outTie.Hop?.AtTheSecond == null ? TiltedOrbitOf(goesOut, double.NegativeInfinity, outUT) : null;
                LowOrbitWait tiltedHome = lands && homeOrbit == null ? TiltedOrbitOf(comesHome, homeUT, double.PositiveInfinity) : null;
                // Without one it is the flight that was read already.
                refusal = LaunchRefusals.NoLowOrbit;
                reason = "no tilted low orbit to wait in";
                if (tiltedOut == null && tiltedHome == null)
                    return null;
                outOrbit = outOrbit ?? tiltedOut;
                homeOrbit = homeOrbit ?? tiltedHome;
            }
            reason = "it does not come straight home to a station that is met wherever it is";
            if (onThePath && (back == null || homeOrbit != null || homeTie.Passes != null))
                return null;
            LaunchPlanRequest where = request;
            Func<MoonTurn, StationOverhead> homeStation = null;
            // What was flown round the planet before the moon would be turned into that orbit too, and its way out past the moon.
            bool onlyComesHome = Array.TrueForAll(trip.ShipCrossings, c => c.To == planetName);
            if (onThePath)
                homeStation = turnedMoon => OnThePath(where, back, turnedMoon, planet.Value, geometry, onlyComesHome);
            var ways = new MoonBends.Ways
            {
                OutTurnsAlone = leaves && outOrbit == null, HomeTurnsAlone = lands && homeOrbit == null,
                OutStretches = leaves && (outOrbit == null || outTie.IsStation),
                HomeStretches = lands && (homeOrbit == null || homeTie.IsStation),
                KeepsEarlyBurn = keepsEarlyBurn,
            };
            MoonTrip turned = trip;
            turned.TouchesPlanet = false;
            // The moons of a tour have to line up at every launch: only a low orbit takes the ground out of that.
            if (stops != null && (ways.OutStretches || ways.HomeStretches))
            {
                refusal = LaunchRefusals.NoLowOrbit;
                reason = "no low orbit was flown at the planet";
                return null;
            }
            MoonBends.Ways? aimed = ways.OutStretches || ways.HomeStretches || tilt != null ? ways : (MoonBends.Ways?)null;
            MoonTurn moon = TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, stops, aimed, tilt, homeStation,
                keepsEarlyBurn: keepsEarlyBurn, limits: request.Limits);
            // The moon's ground turns by itself: before its station or after it the ship waits for that ground in the low
            // orbit it flew there, so the way there and back asks for the moon alone.
            // One that goes on after that ground, or comes back to the station from it, waits before the way down and after the way up.
            GroundVisitOrbits visit = null;
            double metUT = met?.Lock.Meeting.UT ?? (MeetsGround(pieces, trip.MoonName, double.NegativeInfinity, outUT, request.Committed) ? outUT : trip.LastCrossingUT);
            if (met != null && trip.TouchesMoon && moon?.AnyTime != true)
            {
                visit = ReadGroundVisit(trip, pieces, request, met, out reason);
                if (visit == null && ends.DocksBack)
                {
                    refusal = LaunchRefusals.EndsDoNotMeet;
                    return null;
                }
            }
            LowOrbitWait upOrbit = null, downOrbit = null;
            PlanetTie moonGround = default;
            if (visit != null)
            {
                turned.TouchesMoon = false;
                ways.HomeFromGround = visit.Up == null;
                moon = TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, null, ways, limits: request.Limits);
            }
            else if ((met != null || ends.MeetsGroundsAlone) && trip.TouchesMoon && moon?.AnyTime != true
                && TryReadMoonGround(trip, pieces, request, metUT, ends.MeetsGroundsAlone, out upOrbit, out downOrbit, out moonGround))
            {
                turned.TouchesMoon = false;
                moon = TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, stops, aimed, homeStation: homeStation,
                    keepsEarlyBurn: keepsEarlyBurn, limits: request.Limits);
            }
            if (moon == null)
                return null;
            refusal = LaunchRefusals.EndsDoNotMeet;
            if (onThePath)
            {
                if (moon.HomeStation == null)
                    return null;
                homeTie = PlanetTie.StationOnThePath(moon.HomeStation, moon, planet.Value.RotationPeriod);
            }
            if ((leaves && (outWay = MoonWay.TryBuild(false, outTie, moon, outOrbit, out reason)) == null)
                || (lands && (homeWay = MoonWay.TryBuild(true, homeTie, moon, homeOrbit, out reason)) == null)
                || (upOrbit != null && (outWay = MoonWay.TryBuild(false, moonGround, moon, upOrbit, out reason)) == null)
                || (downOrbit != null && (homeWay = MoonWay.TryBuild(true, moonGround, moon, downOrbit, out reason)) == null)
                || (visit != null && (ground = visit.Between(moon, out reason)) == null))
                return null;
            return moon;

            LowOrbitWait TiltedOrbitOf(uint ship, double fromUT, double untilUT)
            {
                BodyOrbitLimits? limits = OrbitLimitsOf(bodies, planetName);
                return !limits.HasValue ? null : LowOrbitWait.TryFindTilted(pieces, ship, planet.Value, fromUT, untilUT,
                    at => StationLadderCoast.JudgeWholeOrbit(limits.Value, at.semiMajorAxis, at.eccentricity) == DirectCoastRefusal.None);
            }
        }

        // What each way stands on at the planet, null for a way that is not flown from or to a place there: its ground, a station, or
        // two stations met as the one stands to the other. False with the reason where an end cannot be met at all.
        private static bool TryReadPlanetTies(
            in LaunchPlanRequest request, in MeetingEnds ends, IStationGeometrySource geometry, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            uint goesOut, uint comesHome, out PlanetTie? outTie, out PlanetTie? homeTie, out string refusal, out string reason)
        {
            List<MoonTrip.Piece> pieces = ends.Pieces;
            StationEnd firstOut = ends.FirstOut, from = ends.From, back = ends.Back, lastHome = ends.LastHome;
            string planetName = ends.Trip.PlanetName;
            double outUT = ends.Trip.CrossingUTs[0], homeUT = ends.Trip.HomeUT;
            double fromUT = (firstOut ?? from)?.Lock.Meeting.UT ?? outUT, backUT = back?.Lock.Meeting.UT ?? homeUT;
            // Between its station and the moon the ship may brake in the air, and a stage it drops there may fall: neither
            // holds the station to the ground, only the ship's own stop there does.
            bool leavesGround = MeetsGround(pieces, planetName, double.NegativeInfinity, fromUT, request.Committed)
                || StandsOnGround(pieces, goesOut, planetName, fromUT, outUT);
            bool landsOnGround = !double.IsNaN(homeUT) && (MeetsGround(pieces, planetName, backUT, double.PositiveInfinity, request.Committed)
                || StandsOnGround(pieces, comesHome, planetName, homeUT, backUT));
            outTie = homeTie = null;
            if ((firstOut != null && StandsOnGround(pieces, goesOut, planetName, fromUT, outUT)) || (lastHome != null && landsOnGround))
            {
                refusal = LaunchRefusals.EndsDoNotMeet;
                reason = "the flight stops on the ground beside two stations of the planet";
                return false;
            }
            refusal = LaunchRefusals.StationOutOfReach;
            StationHop hopOut = null;
            PlanetTie outEnd = default;
            reason = null;
            // Where the one cannot be met as it stands to the other, the flight is timed without it: past a first station of a
            // tilted orbit, which the path does not turn with.
            bool hopsOut = firstOut != null && TryReadHop(firstOut, from, leavesGround, false, goesOut, pieces, planet, request, geometry, out hopOut, out reason, outUT);
            if ((firstOut != null && !hopsOut && firstOut.IsStart)
                || (!hopsOut && !TryReadTie(firstOut ?? from, leavesGround, planet, request, geometry, out outEnd, out reason))
                || !TryReadTie(back, landsOnGround, planet, request, geometry, out PlanetTie homeEnd, out reason))
                return false;
            if (hopsOut)
            {
                outEnd = hopOut.AtTheSecond != null ? from.Tie : PlanetTie.StationAfterAnother(hopOut);
                outEnd.Hop = hopOut;
            }
            if (lastHome != null && TryReadHop(back, lastHome, false, true, comesHome, pieces, planet, request, geometry, out StationHop hopHome, out _))
                homeEnd.Hop = hopHome;
            if (from != null || leavesGround)
                outTie = outEnd;
            if (!double.IsNaN(homeUT) && (back != null || landsOnGround))
                homeTie = homeEnd;
            return true;
        }

        // The low orbit round the moon in which a flight waits for the moon's ground: after it leaves that ground, where
        // it starts there, or before it goes down to it, where it ends there. The one end is then no way of the planet's.
        // False for a flight that meets that ground on both sides of its station, or comes back from it.
        // `joinsItsPlaces`: no orbit from which it would leave with a step.
        private static bool TryReadMoonGround(
            in MoonTrip trip, List<MoonTrip.Piece> pieces, in LaunchPlanRequest request, double dockUT, bool joinsItsPlaces,
            out LowOrbitWait upOrbit, out LowOrbitWait downOrbit, out PlanetTie ground)
        {
            upOrbit = downOrbit = null;
            ground = default;
            TrajectoryMath.BoundaryFrame.BodyRotation? moon = ((IStationGeometrySource)request.Bodies).BodyRotationOf(trip.MoonName);
            bool before = MeetsGround(pieces, trip.MoonName, double.NegativeInfinity, dockUT, request.Committed);
            bool after = MeetsGround(pieces, trip.MoonName, dockUT, double.PositiveInfinity, request.Committed);
            if (!moon.HasValue || !moon.Value.Rotates || before == after)
                return false;
            ground = PlanetTie.Ground(moon.Value.RotationPeriod);
            // The wait is on the ground's side of every way between the planet and the moon: what is flown before one is not turned with that ground.
            if (before && trip.ShipCrossings[0].To == trip.PlanetName)
                upOrbit = OrbitOfTheLander(pieces, moon.Value, request, double.NegativeInfinity, Math.Min(dockUT, trip.CrossingUTs[0]), null, joinsItsPlaces);
            else if (after && double.IsNaN(trip.HomeUT))
                downOrbit = OrbitOfTheLander(pieces, moon.Value, request, Math.Max(dockUT, trip.LastCrossingUT), double.PositiveInfinity, null, joinsItsPlaces);
            return upOrbit != null || downOrbit != null;
        }

        // What the planet's end stands on: `end`, its station, else the ground; the station over the ground when the
        // flight meets both there.
        private static bool TryReadTie(
            StationEnd end, bool meetsGround, in TrajectoryMath.BoundaryFrame.BodyRotation planet, in LaunchPlanRequest request,
            IStationGeometrySource geometry, out PlanetTie tie, out string reason)
        {
            reason = null;
            tie = end?.Tie ?? PlanetTie.Ground(planet.RotationPeriod);
            if (end == null || !meetsGround)
                return true;
            StationOverhead passes = StationOverhead.TryBuild(
                end.Lock.Meeting, geometry.ReadStationOrbit(end.Lock.Candidate.StationPid, end.Lock.Candidate.StationGuid), planet,
                end.Timing.LivePhaseBiasSeconds, end.Timing.StationToleranceSeconds, end.IsStart ? 0.0 : end.Lock.LeadSeconds, out reason,
                MissionPeriodicity.LateLimitSecondsFor(end.Timing));
            if (passes == null)
                return false;
            // The longest wait of any launch (owner ruling 2026-12-24): past it the flight keeps the timing it had.
            if (!(passes.MeanGapSeconds <= StationLadder.LoopLongestWaitSeconds))
            {
                reason = $"the station hardly ever passes over the recorded ground as it did [{passes}]";
                return false;
            }
            tie = PlanetTie.StationOverGround(passes, planet.RotationPeriod);
            return true;
        }

        private const string TurnsUnevenly = "the first of the planet's two stations has a tilted or stretched orbit";

        // The way from one station of the planet to the next, which the ship waits for docked where it comes to the first from
        // the ground or from the moon.
        private static bool TryReadHop(
            StationEnd first, StationEnd second, bool fromGround, bool fromMoon, uint ship, List<MoonTrip.Piece> pieces,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, in LaunchPlanRequest request, IStationGeometrySource geometry, out StationHop hop, out string reason,
            double toTheMoonUT = double.NaN)
        {
            hop = null;
            double leavesUT = first.Lock.Meeting.UT, undocksUT = leavesUT, meetsUT = second.Lock.Meeting.UT;
            LowOrbitWait beside = null;
            StationOverhead overGround = null;
            // Home from the moon the ship comes to the first at its recorded place, and can stay there for whole laps of any orbit.
            bool inWholeLaps = false, mayStayForLaps = fromMoon && request.Settings.WaitsAtEachStop;
            if (fromGround || fromMoon)
            {
                if (!TryFindOrbitOfTheStation(pieces, first, ship, planet, meetsUT, out OrbitSegment orbit, out uint flownBy, out reason))
                    return false;
                reason = TurnsUnevenly;
                inWholeLaps = !LowOrbitWait.IsRound(orbit) || !LowOrbitWait.IsLevel(orbit);
                if (inWholeLaps && !mayStayForLaps && !(fromGround && request.Settings.WaitsAtEachStop) || (beside = LowOrbitWait.AtTheEndOf(orbit, flownBy, planet.GravParameter, first.Timing.PeriodSeconds)) == null)
                    return false;
                leavesUT = beside.LeaveUT;
                undocksUT = orbit.startUT;
            }
            if (fromGround)
            {
                if (!TryReadTie(first, true, planet, request, geometry, out PlanetTie below, out reason))
                    return false;
                overGround = below.Passes;
            }
            StationLiveOrbit live = geometry.ReadStationOrbit(first.Lock.Candidate.StationPid, first.Lock.Candidate.StationGuid);
            reason = TurnsUnevenly;
            // One that starts there leaves with the station as it stands, and hardly ever finds a tilted one turned as its path is.
            double pushedShare = LapAt(first.Lock.Meeting, live, planet, first.Lock.Match.PassUT)?.PushedShare ?? 0.0;
            inWholeLaps |= live.Found && !(LowOrbitWait.IsRound(live.Elements, pushedShare) && LowOrbitWait.IsLevel(live.Elements, pushedShare));
            // Then the ship waits for its moon at the second: in the round and level orbit it flew after that one until it leads there, else
            // docked for whole laps.
            StationHop.WaitAtTheSecond atTheSecond = null;
            if (inWholeLaps && !fromMoon && (fromGround || first.IsStart) && request.Settings.WaitsAtEachStop
                && TryFindOrbitOfTheStation(pieces, second, ship, planet, toTheMoonUT, out OrbitSegment there, out uint stays, out reason))
            {
                LowOrbitWait low = LowOrbitWait.TryFind(pieces, ship, planet, toTheMoonUT, out _, meetsUT);
                LowOrbitWait docked = low != null || (LowOrbitWait.IsRound(there) && LowOrbitWait.IsLevel(there)) ? null
                    : LowOrbitWait.AtTheEndOf(there, stays, planet.GravParameter, second.Timing.PeriodSeconds);
                if (docked != null || low != null)
                    atTheSecond = new StationHop.WaitAtTheSecond
                    {
                        Docked = docked, FirstBiasSeconds = first.Timing.LivePhaseBiasSeconds, LapSeconds = low?.LapSeconds ?? second.Timing.PeriodSeconds,
                    };
            }
            if (inWholeLaps && !mayStayForLaps && atTheSecond == null)
                return false;
            StationTurn turn = StationTurn.TryBuild(
                live, first.Lock.Meeting, first.Timing.LivePhaseBiasSeconds, leavesUT, out reason, StationLeaveBlend.MaxGapAtLeaveMeters);
            if (turn == null)
                return false;
            if (inWholeLaps)
                turn = new NoTurn(turn);
            var withTheFirst = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = planet.BodyName, Rotates = true, RotationPeriod = inWholeLaps ? StandsStillSeconds : 2.0 * Math.PI / turn.Rate,
            };
            StationOverhead passes = StationOverhead.TryBuild(
                second.Lock.Meeting, geometry.ReadStationOrbit(second.Lock.Candidate.StationPid, second.Lock.Candidate.StationGuid), withTheFirst,
                second.Timing.LivePhaseBiasSeconds, second.Timing.StationToleranceSeconds, second.Lock.LeadSeconds, out reason,
                MissionPeriodicity.LateLimitSecondsFor(second.Timing), turn.Radians);
            if (passes == null)
                return false;
            hop = new StationHop(passes, turn, beside, undocksUT, 0.5 * (leavesUT + meetsUT), overGround, planet) { AtTheSecond = atTheSecond };
            // As for a station over the ground (TryReadTie).
            if (inWholeLaps ? !hop.ComesOftenEnough() : !(passes.MeanGapSeconds <= StationLadder.LoopLongestWaitSeconds))
            {
                reason = $"the planet's second station hardly ever stands to the first as it did [{passes}]";
                hop = null;
                return false;
            }
            return true;
        }

        // The turn of a path that keeps its place among the stars, as one that takes this long.
        private const double StandsStillSeconds = 1e15;

        // When the station of the moon stands where the turned flight meets it.
        private static StationOverhead PassesAtTheMoon(
            in LaunchPlanRequest request, StationEnd met, MoonTurn moon, string moonName, IStationGeometrySource geometry,
            bool overTheGround, out string reason)
        {
            // The meeting point goes round the moon as fast as the moon goes round its planet, or, where the flight leaves the
            // station for the moon's own ground, with that.
            var withTheMoon = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = moonName, Rotates = true, RotationPeriod = overTheGround ? moon.MoonDaySeconds : moon.MeanLapSeconds,
            };
            StationLiveOrbit live = geometry.ReadStationOrbit(met.Lock.Candidate.StationPid, met.Lock.Candidate.StationGuid);
            // Only a ship whose approach was recorded beside the station moves across to it.
            bool isNext = !met.IsDestination && !met.IsStart;
            LoopStationApproachPlan approach = !met.IsDestination ? null : StationApproachPlanBuilder.Read(
                met.Lock, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
            return StationOverhead.TryBuild(
                met.Lock.Meeting, live, withTheMoon, met.Timing.LivePhaseBiasSeconds, met.Timing.StationToleranceSeconds,
                isNext || approach?.Mode == StationApproachMode.LiveApproach ? met.Lock.LeadSeconds : 0.0, out reason,
                MissionPeriodicity.LateLimitSecondsFor(met.Timing), overTheGround ? null : (Func<double, double>)moon.TurnRadians);
        }

        private static int CountStopsInSpace(MissionTrip trip)
        {
            int stops = 0;
            for (int i = 0; i < (trip?.Stops.Count ?? 0); i++)
                if (!trip.Stops[i].OnGround)
                    stops++;
            return stops;
        }

        // The later docks with the station of the moon on the visit there that `met` stands for: down to the ground and
        // back, say. What is flown at the moon is turned as one, so that station is there in time at each of them, and they
        // need no timing of their own (where the ground turns under it TurnBothWays refuses). Leaves them out of
        // `stations`; the answer is how many stops of the trip they are.
        private static int LeaveOutDocksBackAt(StationEnd met, in MoonTrip trip, List<StationEnd> stations, MissionTrip flown)
        {
            double[] crossings = trip.CrossingUTs;
            double metUT = met.Lock.Meeting.UT;
            StationMeetingCandidate station = met.Lock.Candidate;
            List<MissionTripStop> docks = flown?.Stops.FindAll(s => !s.OnGround && s.Station.Is(station.StationPid, station.StationGuid))
                ?? new List<MissionTripStop>();
            // A ship meets a station up to some minutes before it docks.
            double dockUT = met.IsStart ? metUT : docks.Find(s => s.DockUT > metUT - StationOriginLock.UndockMatchSeconds)?.DockUT ?? metUT;
            stations.RemoveAll(e => e != met && OnTheVisit(e.Lock.Meeting.UT) && MissionPeriodicity.IsSameAnchorIdentity(
                e.Lock.Candidate.StationPid, e.Lock.Candidate.StationGuid, station.StationPid, station.StationGuid));
            return docks.FindAll(s => OnTheVisit(s.DockUT)).Count;

            bool OnTheVisit(double ut) => ut > dockUT + StationOriginLock.UndockMatchSeconds
                && !Array.Exists(crossings, crossingUT => crossingUT > metUT && crossingUT < ut);
        }

        // A station the flight starts at, docks with or comes back to, and how it is timed.
        private sealed class StationEnd
        {
            public StationLockResult Lock;
            public PhaseConstraint Timing;
            public bool IsDestination, IsStart;

            public PlanetTie Tie => PlanetTie.Station(Timing.PeriodSeconds, Timing.LivePhaseBiasSeconds);
        }

        // The start station, and again where a round trip docks with it. False with the reason when the flight
        // starts at one whose live orbit is not the recorded one.
        private static bool TryAddStartStation(
            in LaunchPlanRequest request, List<StationEnd> stations, ref string refusal, ref string reason)
        {
            if (request.Trip?.StartFocus.IsSet != true)
                return true;
            double ut0 = request.Extraction.UT0;
            refusal = LaunchRefusals.StartsAtStation;
            reason = "the station it starts at is not on its recorded orbit";
            StationLockResult start = request.OriginLock;
            if (!request.OriginRead || !start.HaveMeeting || !StationLadder.TryBuildOriginConstraint(start, ut0, out PhaseConstraint origin))
                return false;
            stations.Add(new StationEnd { Lock = start, Timing = origin, IsStart = true });
            if (!request.Trip.ReturnFocus.IsSet)
                return true;
            StationLockResult back = StationOriginLock.ReadReturn(
                request.Trip, request.Tree, MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                request.Committed, request.Bodies as IStationGeometrySource);
            reason = "the station it comes back to is not on its recorded orbit";
            if (!back.HaveMeeting || !StationLadder.TryBuildOriginConstraint(back, ut0, out PhaseConstraint again))
                return false;
            stations.Add(new StationEnd { Lock = back, Timing = again });
            return true;
        }

        // The one station the flight meets, as it is timed.
        private static bool TryFindStation(
            in ConstraintExtraction extraction, in StationLockResult stationLock, out PhaseConstraint station)
        {
            station = default;
            int found = 0;
            for (int i = 0; extraction.Constraints != null && i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                {
                    station = extraction.Constraints[i];
                    found++;
                }
            return found == 1 && stationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(stationLock.Candidate);
        }

        // What else is up when the ship waits, or changes its coast. The planet's ground fits the path up to the way out
        // and from the way home on, and the moon's own ground the same way where the ship waits for that.
        private static bool TryReadCompanions(
            in MoonTrip trip, MoonWay outWay, MoonWay homeWay, MoonMeeting.GroundVisit ground, in LaunchPlanRequest request, IReadOnlyList<Recording> riders,
            out LowOrbitCompanions companions, out string reason)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            if (outWay == null && homeWay == null && ground?.Down == null && ground?.Up == null)
                return true;
            IReadOnlyList<Recording> committed = request.Committed;
            string planetName = trip.PlanetName, moonName = trip.MoonName;
            double fromUT = outWay?.FitsGroundUntilUT ?? double.NegativeInfinity, untilUT = homeWay?.FitsGroundFromUT ?? double.PositiveInfinity;
            bool isUp = outWay?.LowOrbit?.BodyName == moonName, isDown = homeWay?.LowOrbit?.BodyName == moonName;
            double moonFromUT = isUp ? fromUT : double.NegativeInfinity, moonUntilUT = isDown ? untilUT : double.PositiveInfinity;
            if (ground != null)
            {
                // Its own ground fits the path between the two waits alone.
                double downUT = ground.Down?.TurnsAtUT ?? double.NegativeInfinity, upUT = ground.Up?.TurnsAtUT ?? double.PositiveInfinity;
                return TryReadCompanions(new[] { outWay, ground.Down, ground.Up, homeWay }, rec =>
                    MeetsGround(rec, planetName, fromUT, untilUT, committed) ? planetName
                    : (ground.Down != null && MeetsGround(rec, moonName, double.NegativeInfinity, downUT, committed))
                        || (ground.Up != null && MeetsGround(rec, moonName, upUT, double.PositiveInfinity, committed)) ? moonName : null,
                    planetName, request, riders, out companions, out reason);
            }
            return TryReadCompanions(new[] { outWay, homeWay }, rec => MeetsGround(rec, planetName, fromUT, untilUT, committed) ? planetName
                : (isUp || isDown) && MeetsGround(rec, moonName, moonFromUT, moonUntilUT, committed) ? moonName : null,
                planetName, request, riders, out companions, out reason);
        }

        // The same for any ways, `comesDownOn` being the body a recording comes down on while its ground does not fit the
        // path. False with the reason when some of it cannot be drawn then: a ship that comes down there would come down
        // beside its place, and one that does more than go round its orbit or stand has nowhere to be while the clock does.
        private static bool TryReadCompanions(
            MoonWay[] ways, Func<Recording, string> comesDownOn, string planetName, in LaunchPlanRequest request, IReadOnlyList<Recording> riders,
            out LowOrbitCompanions companions, out string reason)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            HashSet<int> hidden = HiddenAtTheStation(request);
            var vessels = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in request.MemberWindowByIndex)
            {
                Recording rec = committed[member.Key];
                if (hidden.Contains(member.Key))
                    continue;
                string down = comesDownOn(rec);
                if (down != null)
                {
                    reason = $"'{rec.VesselName}' comes down on {down} between the way out and the way home";
                    return false;
                }
                AddRow(vessels, rec, member.Key);
            }
            foreach (MoonWay way in ways)
            {
                if (way == null)
                    continue;
                double maxGap = LandingWait.MaxGapShare * request.Bodies.Radius(planetName);
                if (!TryReadCompanionsAt(way, way.ChangesFromUT, way.TurnsAtUT, way.LowOrbit?.LongestOverGround(way.Tie.TurnRate) ?? 0.0,
                        way.LowOrbit?.MaxGapMeters ?? maxGap, vessels, request, companions, out reason))
                    return false;
                foreach (LowOrbitWait docked in new[] { way.Tie.Hop?.Beside, way.Tie.Hop?.AtTheSecond?.Docked })
                    if (docked != null && !TryReadCompanionsAt(way, docked.LeaveUT, docked.LeaveUT, way.Tie.Hop.Passes.PeriodSeconds, docked.MaxGapMeters,
                            vessels, request, companions, out reason))
                        return false;
            }
            var stages = new HashSet<Recording>(riders);
            for (int i = 0; i < committed.Count; i++)
                if (stages.Contains(committed[i]) && comesDownOn(committed[i]) != null)
                    companions.AddComesDown(i);
            return true;
        }

        // What is up beside the ship when it waits at `changeUT` for up to `longest` seconds: it goes on alone or stands on the ground.
        private static bool TryReadCompanionsAt(
            MoonWay way, double changeUT, double turnsAtUT, double longest, double maxGapMeters, Dictionary<string, List<int>> vessels, in LaunchPlanRequest request,
            LowOrbitCompanions companions, out string reason)
        {
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            foreach (List<int> rows in vessels.Values)
            {
                if (!IsUpAcross(rows, changeUT, request) || way.Flies(committed[rows[0]].VesselPersistentId))
                    continue;
                bool stands = StandsOnTheGround(rows, changeUT, committed, request.Settings.KnowsLoneStands);
                if (!stands && !GoesOnAlone(rows, changeUT, Math.Max(LongestBesideSeconds, longest), maxGapMeters, request.Tree, committed, request.Bodies))
                {
                    reason = $"'{committed[rows[0]].VesselName}' flies on beside the ship [{way}]";
                    return false;
                }
                foreach (int m in rows)
                    if (stands)
                        companions.AddStands(m, changeUT);
                    else
                        companions.AddGoesOn(m, committed[m].RecordingId, new LowOrbitCompanions.Left { FromUT = changeUT, TurnsAtUT = turnsAtUT });
            }
            return true;
        }

        // A ship that is drawn before the instant and after it.
        private static bool IsUpAcross(List<int> rows, double ut, in LaunchPlanRequest request)
        {
            bool before = false, after = false;
            foreach (int m in rows)
            {
                before |= request.MemberWindowByIndex[m].StartUT < ut - 1.0;
                after |= request.MemberWindowByIndex[m].EndUT > ut + 1.0;
            }
            return before && after;
        }

        // Whether some of it is on the ground of the body between the two instants, in its air or low over it.
        private static bool MeetsGround(
            Recording rec, string bodyName, double fromUT, double untilUT, IReadOnlyList<Recording> committed)
        {
            var touched = new HashSet<string>(StringComparer.Ordinal);
            GhostPlaybackLogic.CollectSurfaceCoupledBodies(rec, touched, committed, fromUT, untilUT);
            return touched.Contains(bodyName);
        }

        private static bool MeetsGround(
            IReadOnlyList<MoonTrip.Piece> pieces, string bodyName, double fromUT, double untilUT, IReadOnlyList<Recording> committed)
        {
            foreach (MoonTrip.Piece piece in pieces)
                if (MeetsGround(piece.Recording, bodyName, Math.Max(fromUT, piece.FromUT), Math.Min(untilUT, piece.ToUT), committed))
                    return true;
            return false;
        }

        // Whether `ship` itself stops on the ground of the body in that time.
        private static bool StandsOnGround(IReadOnlyList<MoonTrip.Piece> pieces, uint ship, string bodyName, double fromUT, double untilUT)
        {
            foreach (MoonTrip.Piece piece in pieces)
                for (int s = 0; piece.Recording.VesselPersistentId == ship && s < (piece.Recording.TrackSections?.Count ?? 0); s++)
                {
                    TrackSection at = piece.Recording.TrackSections[s];
                    if ((at.environment == SegmentEnvironment.SurfaceStationary || at.environment == SegmentEnvironment.SurfaceMobile)
                        && at.endUT > Math.Max(fromUT, piece.FromUT) && at.startUT < Math.Min(untilUT, piece.ToUT)
                        && string.Equals(GhostPlaybackLogic.SectionBody(at), bodyName, StringComparison.Ordinal))
                        return true;
                }
            return false;
        }

        // The pieces of the station that the live one stands for.
        private static HashSet<int> HiddenAtTheStation(in LaunchPlanRequest request)
        {
            var hidden = new HashSet<int>();
            LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(
                request.StationLock, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
            if (approach != null)
                hidden.UnionWith(approach.HiddenAfterDockMembers);
            return hidden;
        }

        /// <summary>
        /// Times such a mission by <see cref="ReadMoonMeeting"/>, a loop from its own anchor and a route from its
        /// chain's base, one flight at a time. A refusal (one rate-limited line names why) leaves the mission its
        /// other methods.
        /// </summary>
        internal static string TimeByMoonMeeting(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            Mission mission = request.Mission;
            bool chainGoesOn = request.Settings.KeepsLaunchChain;
            if (chainGoesOn && mission.RouteLadderBaseDeferred)
                return LaunchRefusals.BaseDeferred;
            LowOrbitMeeting meeting = ReadMoonMeeting(
                request, out MoonTrip trip, out PhaseConstraint station, out StationLockResult next, out string refusal,
                out string reason, out List<StationLockResult> further);
            // Of a flight with a station the schedule takes no docked time out: that would let the moon go on under what is flown
            // afterwards. Such time is played in full (ApplyStayCuts says so), and the launch stays timed. Between two grounds
            // nothing is timed after the last crossing and wait.
            if (meeting != null)
            {
                double lastTimedUT = meeting.LetsDockedTimeOut ? ((MoonMeeting)meeting).LastTimedUT : double.NaN;
                MissionRelaunchSchedule.StayCuts stayCuts = meeting.LetsDockedTimeOut ? StayCutsAfter(request, lastTimedUT) : null;
                double spacing = ScheduleSpacing(mission, stayCuts, request.CadenceSeconds);
                IReadOnlyList<StationCommittedLaunch> pins = null;
                double nowUT = double.NaN;
                string chain = null;
                bool isLoop = !mission.IsRouteOwned;
                if (chainGoesOn)
                {
                    nowUT = mission.RouteLadderBuildUT;
                    pins = StationLaunchCommitment.For(mission.Id, spacing);
                    if (pins == null && mission.RouteLadderNextSet)
                        pins = new[] { mission.RouteLadderNext };
                }
                else if (isLoop && request.Bodies is ILaunchClock clock && !double.IsNaN(clock.NowUT))
                {
                    // The station's reading changes when it is pushed: a ship that has left flies on as it
                    // left, only the launches still to come are found again.
                    nowUT = clock.NowUT;
                    chain = StationLaunchCommitment.LoopChain(
                        request.Extraction.UT0, mission.LoopAnchorUT,
                        request.Settings.StartsOver ? mission.LoopTrueWindowsFromUT : double.NaN, ChainOf(request.Settings));
                    pins = StationLaunchCommitment.For(mission.Id, spacing, chain: chain);
                }
                if (StationLadder.TryBuildOverheadSchedule(
                        station, meeting, MissionRelaunchSchedule.StayCuts.StartLater(request.Extraction.UT0, stayCuts), request.ReferenceUT, out MissionRelaunchSchedule sched, spacing,
                        pins, chainGoesOn ? mission.RouteLadderBase : default, mission.Id,
                        nowUT, spanSeconds: request.Span, isLoop: isLoop,
                        meetsLaterToo: next.HaveCandidate, stayCuts: stayCuts, lastTimedEventUT: lastTimedUT))
                {
                    // The clock of 1.0.6 is tried beside the loop's own and has a chain of its own: what it says there is nobody else's.
                    if ((request.Settings.AnnouncesLaunches || (chain != null && request.Settings.FollowsTimingOf106)) && !double.IsNaN(nowUT)
                        && (isLoop || double.IsNaN(mission.LoopTrueWindowsFromUT)))
                        StationLaunchCommitment.Publish(mission.Id, spacing, sched.ResolvedStationLaunches, chain: chain);
                    launch.LaterDockLock = next;
                    launch.FurtherDockLocks = further;
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                    launch.CadenceSeconds = Math.Max(
                        PlayedSpan(stayCuts, request.Span), double.IsNaN(sched.MinIntervalSeconds) ? spacing : sched.MinIntervalSeconds);
                    launch.OverlapCadenceSeconds = OneShipAtATime(launch.CadenceSeconds, request.Span);
                    if (!SuppressLogging)
                    {
                        var ic = CultureInfo.InvariantCulture;
                        ParsekLog.InfoRateLimited("Mission", "moon-meeting-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} {(meeting is MoonRoundTrip ? $"leaves {trip.MoonName} for its station round {trip.PlanetName} and comes back" : station.BodyName == trip.MoonName && !((MoonMeeting)meeting).MeetsAtTheMoon && !trip.VisitsSeveralMoons ? "waits between the grounds of " + trip.PlanetName + " and " + trip.MoonName : !((MoonMeeting)meeting).MeetsAtTheMoon && !trip.VisitsSeveralMoons ? "meets " + trip.MoonName + " by its station round " + trip.PlanetName : "meets its station round " + string.Join(" and ", trip.Moons ?? new[] { trip.MoonName }))}: " +
                            $"[{meeting}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s", 60.0);
                    }
                    return null;
                }
                refusal = LaunchRefusals.NoSchedule;
                reason = "the schedule did not build";
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-meeting-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} is not timed to a station round a moon: {reason}", 10.0);
            return refusal;
        }
    }
}
