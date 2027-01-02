using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // A flight between a planet and one of its own moons, launched whenever the launch site and the
    // moon stand to each other as recorded, and flown turned to where the moon is (MoonTurn).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The launches a mission between a planet and its moon can be taken on, or null with
        /// <paramref name="refusal"/> and its <paramref name="reason"/> in words. A flight to one moon may meet no station in orbit:
        /// turning the flight would carry the meeting away from where the station passes. A base on the ground turns
        /// along, and a flight to several moons is timed to its stations (<see cref="ReadTourStations"/>).
        /// <paramref name="next"/>: the reading of the station it flies on to, when that is one. Pure apart
        /// from the reads of the bodies.
        /// </summary>
        private static MoonTurn ReadMoonTurn(
            in LaunchPlanRequest request, out MoonTrip trip, out StationLockResult next, out string refusal, out string reason)
        {
            trip = default;
            next = default;
            ConstraintExtraction extraction = request.Extraction;
            IBodyInfo bodyInfo = request.Bodies;
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            if (!(bodyInfo is IMoonOrbitSource) || !(bodyInfo is IStationGeometrySource))
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            // What several vessels ask of the others' timing a flight to several moons answers by itself.
            bool isRead = TryReadMoonTrip(request, out trip, out List<MoonTrip.Piece> pieces, out bool several, out reason);
            if (extraction.Support != Support.Supported && !(several && extraction.Support == Support.UnsupportedRendezvous))
            {
                reason = "the flight cannot be timed (" + extraction.Support + ")";
                return null;
            }
            if (!several && request.Trip?.StartFocus.IsSet == true)
            {
                refusal = LaunchRefusals.StartsAtStation;
                reason = "the flight starts at a station in orbit";
                return null;
            }
            if (!several && MeetsStationInOrbit(extraction, request.StationLock))
            {
                refusal = LaunchRefusals.MeetsStationInOrbit;
                reason = "the flight meets a station in orbit";
                return null;
            }
            if (!isRead)
                return null;
            // A flight that has its stations as it was flown never waits for one: where they cannot time it, the
            // moons alone say when it leaves.
            bool needsStations = !request.Settings.ReadsStationsAsFlown;
            List<MoonTour.StationStop> stops = null;
            if (several && request.Settings.UsesTripStations
                && !ReadTourStations(request, out stops, out next, out refusal, out reason))
            {
                if (needsStations)
                    return null;
                stops = null;
            }
            MoonTurn turned = TurnToMoon(trip, pieces, bodyInfo, out refusal, out reason, stops, keepsEarlyBurn: request.Settings.KeepsEarlyBurns, takesRiders: request.Settings.KeepsEarlyBurns, limits: request.Limits);
            if (turned == null && stops?.Count > 0 && !needsStations)
            {
                stops = null;
                turned = TurnToMoon(trip, pieces, bodyInfo, out refusal, out reason, limits: request.Limits);
            }
            if (stops == null)
                next = default;
            return turned;
        }

        // The way between a planet and its moons that the mission draws. The planets of a star are no such moons: a
        // flight between several of those is timed by its transfer windows.
        private static bool TryReadMoonTrip(
            in LaunchPlanRequest request, out MoonTrip trip, out List<MoonTrip.Piece> pieces, out bool several, out string reason)
        {
            pieces = MoonTripPieces.DrawnPieces(
                request.MemberWindowByIndex, request.Committed, CollectLoopRiders(request));
            bool isRead = MoonTrip.TryRead(pieces, GroundOf(pieces, request.Committed), request.Bodies, out trip, out reason);
            several = isRead && trip.VisitsSeveralMoons && GoesRoundABody(trip.PlanetName, request.Bodies);
            return isRead;
        }

        // False for a sun: what goes round it are planets.
        private static bool GoesRoundABody(string body, IBodyInfo bodies) => !string.IsNullOrEmpty(bodies.ReferenceBodyName(body));

        /// <summary>True for a loop that visits several moons of one planet: its stations are timed together with those
        /// moons, so it keeps the trip that names them.</summary>
        private static bool MeetsStationsOnATour(in LaunchPlanRequest read)
        {
            if (read.Settings.FollowsEarlierRules || !(read.Bodies is IMoonOrbitSource) || !(read.Bodies is IStationGeometrySource))
                return false;
            TryReadMoonTrip(read, out _, out _, out bool several, out _);
            return several;
        }

        // Every meeting with a station in orbit of a flight whose stations time its launches. False with the reason
        // when one of them is not where the recording left it, or is a dock the trip does not name.
        private static bool ReadTourStations(
            in LaunchPlanRequest request, out List<MoonTour.StationStop> stops, out StationLockResult next,
            out string refusal, out string reason)
        {
            stops = new List<MoonTour.StationStop>();
            var stations = new List<StationLockFocus>();
            next = default;
            refusal = LaunchRefusals.StationNotLocked;
            var geometry = (IStationGeometrySource)request.Bodies;
            MissionTrip trip = request.Trip;
            if (trip == null)
            {
                refusal = LaunchRefusals.MeetsStationInOrbit;
                reason = "the flight meets a station in orbit its trip does not name";
                return !MeetsStationInOrbit(request.Extraction, request.StationLock);
            }
            reason = "the station the flight starts at is not in its place";
            if (trip.StartFocus.IsSet && !AddTourStop(stops, stations, request.OriginLock, trip.StartFocus, 0.0, geometry))
                return false;
            if (trip.DestinationFocus.IsSet)
            {
                reason = "the station the flight docks with is not in its place";
                // Only a ship whose approach was recorded beside the station moves across to it.
                LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(
                    request.StationLock, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
                if (request.StationLock.State != StationLockState.Locked
                    || !AddTourStop(stops, stations, request.StationLock, trip.DestinationFocus,
                        approach?.Mode == StationApproachMode.LiveApproach ? request.StationLock.LeadSeconds : 0.0, geometry))
                    return false;
            }
            reason = "the station the flight goes on to is not in its place";
            StationLockFocus on = FocusAfterTheFirst(request);
            if (ReadLaterStation(request.Mission, on, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies, out next))
            {
                if (!AddTourStop(stops, stations, next, on, next.LeadSeconds, geometry))
                    return false;
            }
            else if (trip.ReturnFocus.IsSet)
            {
                next = StationOriginLock.ReadReturn(
                    trip, request.Tree, MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                    request.Committed, geometry);
                if (!AddTourStop(stops, stations, next, trip.ReturnFocus, next.LeadSeconds, geometry))
                    return false;
            }
            for (int i = 0; i < trip.Stops.Count; i++)
            {
                bool timed = trip.Stops[i].OnGround;
                for (int j = 0; j < stations.Count && !timed; j++)
                    timed = trip.Stops[i].Station.Is(stations[j].StationPid, stations[j].StationGuid);
                if (!timed)
                {
                    refusal = LaunchRefusals.StationsNotTimed;
                    reason = "the flight stops at a station that does not time it";
                    return false;
                }
            }
            reason = null;
            return true;
        }

        // The station the flight goes on to from the first it docks with. A route is told it only round the body of the
        // one before.
        private static StationLockFocus FocusAfterTheFirst(in LaunchPlanRequest request)
        {
            StationLockFocus on = StationNextLock.FocusFor(request.Mission, request.Trip);
            int later = Math.Max(request.Trip?.NextStationIndex ?? -1, request.Trip?.BackAtDestinationIndex ?? -1);
            return !on.IsSet && later >= 0 && !request.Trip.ReturnFocus.IsSet
                ? request.Trip.FocusAt(request.Trip.Stops[later].DockUT) : on;
        }

        private static bool AddTourStop(
            List<MoonTour.StationStop> stops, List<StationLockFocus> stations, in StationLockResult reading, in StationLockFocus focus, double leadSeconds,
            IStationGeometrySource geometry)
        {
            if (!reading.HaveMeeting || !reading.LiveRead || reading.Match.Class != StationOrbitClass.Match)
                return false;
            TrajectoryMath.BoundaryFrame.BodyRotation? moon = geometry.BodyRotationOf(reading.Meeting.BodyName);
            if (!moon.HasValue)
                return false;
            StationLockFocus own = focus;
            int station = stations.FindIndex(
                s => MissionPeriodicity.IsSameAnchorIdentity(s.StationPid, s.StationGuid, own.StationPid, own.StationGuid));
            if (station < 0)
            {
                station = stations.Count;
                stations.Add(focus);
            }
            stops.Add(TourStop(
                station, reading.Meeting, geometry.ReadStationOrbit(focus.StationPid, focus.StationGuid), moon.Value,
                leadSeconds, reading.ToleranceSeconds > 0.0 ? reading.ToleranceSeconds : 1.0, reading.Match.BiasSeconds));
            return true;
        }

        /// <summary>A meeting with the station <paramref name="live"/> round <paramref name="moon"/>, before which
        /// the ship has <paramref name="leadSeconds"/> to move across to it. The station is
        /// <paramref name="biasSeconds"/> ahead of the recording, its orbit being the recorded one. Pure.</summary>
        internal static MoonTour.StationStop TourStop(
            int station, StationMeetingPoint meeting, StationLiveOrbit live, TrajectoryMath.BoundaryFrame.BodyRotation moon,
            double leadSeconds, double toleranceSeconds, double biasSeconds)
        {
            var drift = new StationOverhead.Drift();
            return new MoonTour.StationStop
            {
                Moon = meeting.BodyName, Station = station, Meeting = meeting, Live = live, ToleranceSeconds = toleranceSeconds,
                LeadSeconds = leadSeconds,
                // The clock keeps the station on time, so only how far off and how aslant it passes is asked. The
                // way it flew through the recorded meeting is read where it was, not where it has drifted to.
                PassesOn = turn => StationOverhead.TryBuild(
                    meeting, live, moon, biasSeconds, toleranceSeconds, leadSeconds, out _, turnRadians: turn, drift: drift),
            };
        }

        // The launches on which the moon of `trip` is on the turned path, or can be aimed at. With `aimedWays` its
        // ships are aimed whatever the moon does: the planet's end asks for more, or the part at the moon is turned into the orbit
        // of its station (`tilt`), or the way home ends at a station on the turned path (`homeStation`). `endsAt`: the last of
        // several moons, where the way to it is flown longer or shorter (MoonTour.EndsAt). `keepsEarlyBurn`: a flight that cannot be
        // aimed on the short way to a big burn soon after the moon is aimed after that burn, and with `takesRiders` one that lets a
        // ship go too near the moon's edge to be aimed after it takes that one along on its new coast.
        private static MoonTurn TurnToMoon(
            in MoonTrip trip, List<MoonTrip.Piece> pieces, IBodyInfo bodyInfo, out string refusal, out string reason,
            IReadOnlyList<MoonTour.StationStop> stops = null, MoonBends.Ways? aimedWays = null,
            Func<double, double, TrajectoryMath.AxisTurn?> tilt = null, Func<MoonTurn, StationOverhead> homeStation = null, string endsAt = null,
            bool keepsEarlyBurn = false, bool takesRiders = false, SpeedLimits limits = default)
        {
            var orbits = (IMoonOrbitSource)bodyInfo;
            var geometry = (IStationGeometrySource)bodyInfo;
            refusal = LaunchRefusals.MoonOutOfPlace;
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(trip.PlanetName);
            if (!planet.HasValue)
            {
                reason = "the planet's turning is not known";
                return null;
            }
            if (trip.VisitsSeveralMoons)
            {
                if (!GoesRoundABody(trip.PlanetName, bodyInfo))
                {
                    // Several planets: TimeByTour aims every way between them.
                    reason = "the flight visits planets, not moons of one planet";
                    return null;
                }
                MoonTour moons = MoonTour.TryRead(trip, orbits, geometry, bodyInfo, out reason, limits);
                if (moons != null && stops != null && !moons.TryTimeTo(stops, out reason))
                {
                    refusal = LaunchRefusals.StationOutOfReach;
                    return null;
                }
                if (moons != null && endsAt != null && !moons.TryEndAt(endsAt))
                {
                    reason = "no station times the way to " + endsAt;
                    return null;
                }
                moons?.TurnIntoStationOrbits();
                MoonTurn several = moons == null ? null
                    : MoonTurn.TryBuildTour(trip, pieces, moons, planet.Value, out reason);
                if (several != null)
                    refusal = null;
                return several;
            }
            StationLiveOrbit moonOrbit = orbits.ReadBodyOrbit(trip.MoonName);
            double moonSpin = bodyInfo.RotationPeriod(trip.MoonName), moonReach = bodyInfo.SoiRadius(trip.MoonName);
            reason = null;
            MoonTurn turned = aimedWays.HasValue ? null
                : MoonTurn.TryBuild(trip, moonOrbit, planet.Value, moonSpin, moonReach, out reason);
            if (turned == null || turned.FurthestMissMeters > MoonTurn.SeamlessShareOfReach * moonReach)
            {
                // Not on the turned path every time: the ship is aimed at it on the way.
                TrajectoryMath.BoundaryFrame.BodyRotation? moon = geometry.BodyRotationOf(trip.MoonName);
                MoonTurn aimed = MoonTurn.TryBuildAimed(
                    trip, pieces, moonOrbit, planet.Value,
                    moon?.GravParameter ?? double.NaN, moonSpin, moonReach, out string notAimed, aimedWays ?? default,
                    moon ?? default, tilt, homeStation, limits);
                turned = aimed ?? turned;
                for (int with = 0; with < (takesRiders ? 2 : 1) && turned == null && keepsEarlyBurn && !aimedWays.HasValue; with++)
                    turned = MoonTurn.TryBuildAimed(
                        trip, pieces, moonOrbit, planet.Value, moon?.GravParameter ?? double.NaN, moonSpin, moonReach, out _,
                        new MoonBends.Ways { KeepsEarlyBurn = true, TakesRiders = with == 1 }, moon ?? default, limits: limits);
                reason = turned != null ? null : reason != null ? reason + "; " + notAimed : notAimed;
            }
            if (turned != null)
                refusal = null;
            return turned;
        }

        /// <summary>The bodies whose ground <paramref name="pieces"/> have to stay over. Pure.</summary>
        private static HashSet<string> GroundOf(IReadOnlyList<MoonTrip.Piece> pieces, IReadOnlyList<Recording> committed)
        {
            var touched = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pieces.Count; i++)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(pieces[i].Recording, touched, committed);
            return touched;
        }

        private static bool MeetsStationInOrbit(in ConstraintExtraction extraction, in StationLockResult stationLock)
        {
            for (int i = 0; extraction.Constraints != null && i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                    return true;
            return stationLock.State == StationLockState.MultipleStations
                || (stationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(stationLock.Candidate));
        }

        // The recorded instant after which nothing of such a flight is timed: it stands on the ground or stays round the body it is at.
        private static double LastTimedOf(MoonTurn moon, in MoonTrip trip)
            => Math.Max(moon.LastStationUT, moon.Bends != null ? Math.Max(trip.LastCrossingUT, moon.Bends.LastEndUT) : trip.LastCrossingUT);

        /// <summary>
        /// Times a mission between a planet and its moon by <see cref="ReadMoonTurn"/>, in place of the
        /// windows it has: a player's loop counts its launches from its own anchor, a mission that carries
        /// a launch chain from the chain's base (<see cref="LaunchSettings.KeepsLaunchChain"/>). One flight at
        /// a time: a loop to one moon that already flies several at once, one from each of its windows, keeps them.
        /// One rate-limited line says why a mission keeps its windows. Until a hand-over from an earlier clock
        /// is settled (<see cref="Mission.LoopTrueWindowsFromUT"/>) a chain announces no launch.
        /// </summary>
        internal static string TimeByMoonTurn(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            bool chainGoesOn = request.Settings.KeepsLaunchChain;
            string refusal = null, reason = null;
            MoonTrip trip = default;
            StationLockResult next = default;
            MoonTurn moon = null;
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            if (chainGoesOn && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the chain's cursors yet)";
            }
            else
                moon = ReadMoonTurn(request, out trip, out next, out refusal, out reason);
            if (moon != null && !trip.VisitsSeveralMoons && request.Settings.LaunchesFromEveryWindow
                && OverlapsAtItsWindows(request, launch, roundASun: !GoesRoundABody(trip.PlanetName, request.Bodies)))
            {
                refusal = LaunchRefusals.SeveralAtOnce;
                reason = "several of its flights are under way at once, one from each of its windows";
            }
            // One turn and one time have the moons in place, not what the ship meets there: where it can wait at its stops for that, it does.
            else if (moon != null && trip.VisitsSeveralMoons && TimeByWaitsAtEachStop(request, new LaunchPlan { CadenceSeconds = request.CadenceSeconds }) == null)
            {
                refusal = LaunchRefusals.WaitsAtItsStops;
                reason = "it waits at each of its stops until the next one is in place";
            }
            else if (moon != null)
            {
                double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT;
                double lastFitUT = LastTimedOf(moon, trip);
                MissionRelaunchSchedule.StayCuts stayCuts = StayCutsAfter(request, lastFitUT);
                double spacing = ScheduleSpacing(mission, stayCuts, request.CadenceSeconds);
                // Only a launch chain has a base and launches to keep: a loop's launches all follow from
                // its anchor. Those of one timed by its stations hang on how these are read too, and a ship that
                // has left flies on as it left.
                IReadOnlyList<StationCommittedLaunch> pins = null;
                double buildUT = double.NaN;
                string chain = null;
                if (chainGoesOn)
                {
                    buildUT = mission.RouteLadderBuildUT;
                    pins = StationLaunchCommitment.For(mission.Id, spacing);
                    if (pins == null && mission.RouteLadderNextSet)
                        pins = new[] { mission.RouteLadderNext };
                }
                else if (moon.MeetsStations && request.Settings.CountsFromItsAnchor && request.Bodies is ILaunchClock clock)
                {
                    buildUT = clock.NowUT;
                    chain = StationLaunchCommitment.LoopChain(
                        request.Extraction.UT0, mission.LoopAnchorUT,
                        request.Settings.StartsOver ? mission.LoopTrueWindowsFromUT : double.NaN, ChainOf(request.Settings));
                    pins = StationLaunchCommitment.For(mission.Id, spacing, chain: chain);
                }
                if (StationLadder.TryBuildMoonSchedule(
                        moon, request.Extraction.UT0, request.ReferenceUT, out MissionRelaunchSchedule sched, spacing, stayCuts,
                        lastFitUT, pins, chainGoesOn ? mission.RouteLadderBase : default, mission.Id,
                        buildUT,
                        moon.MeetsStations ? request.StationLock.Candidate.StationPid : 0u,
                        !next.HaveCandidate ? default(StationRole?) : request.Trip.ReturnFocus.IsSet && double.IsNaN(mission.RouteNextDockUT)
                            ? StationRole.Return : StationRole.Next,
                        isLoop: request.Settings.CountsFromItsAnchor))
                {
                    // The clock of 1.0.6 is tried beside the loop's own and has a chain of its own: what it says there is nobody else's.
                    if ((request.Settings.AnnouncesLaunches || (chain != null && request.Settings.FollowsTimingOf106)) && !double.IsNaN(buildUT)
                        && (!chainGoesOn || double.IsNaN(mission.LoopTrueWindowsFromUT)))
                        StationLaunchCommitment.Publish(mission.Id, spacing, sched.ResolvedStationLaunches, chain: chain);
                    launch.LaterDockLock = next;
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                    launch.CadenceSeconds = Math.Max(
                        PlayedSpan(stayCuts, spanEndUT - spanStartUT),
                        double.IsNaN(sched.MinIntervalSeconds) ? spacing : sched.MinIntervalSeconds);
                    launch.OverlapCadenceSeconds = OneShipAtATime(launch.CadenceSeconds, spanEndUT - spanStartUT);
                    if (!SuppressLogging)
                    {
                        var ic = CultureInfo.InvariantCulture;
                        ParsekLog.InfoRateLimited("Mission", "moon-turn-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} turns to {string.Join(" and ", trip.Moons)} " +
                            $"round {trip.PlanetName}: [{moon}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s " +
                            $"stayCuts={(stayCuts != null ? stayCuts.Cuts.Count : 0).ToString(ic)}", 60.0);
                    }
                    return null;
                }
                refusal = LaunchRefusals.NoSchedule;
                reason = "the schedule did not build";
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-turn-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} is not turned to a moon: {reason}", 10.0);
            return refusal;
        }

        // Whether the windows it would keep find one flight still under way when the next one leaves. A flight that goes on
        // round the Sun for longer than one of its windows is a tour (TimeByTour), also with an interval nobody set, which
        // asks for no second ship: a turn leaves its burns out there off their path.
        private static bool OverlapsAtItsWindows(in LaunchPlanRequest request, LaunchPlan asRecorded, bool roundASun)
        {
            LaunchPlan windows = asRecorded.Copy();
            if (TimeByWholePeriods(request, windows) != null || windows.RelaunchSchedule != null)
                return false;
            bool everyWindow = roundASun && request.Settings.UntouchedFliesOneShip && IsUntouchedInterval(request.Mission);
            return (everyWindow ? request.Periods.P : windows.OverlapCadenceSeconds) < request.Span;
        }
    }
}
