using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The stations a flight round the Sun docks with round several moons of its target
    // (docs/dev/route-and-loop-rules.md, section 11): MoonsArrivalAim has the ship arrive when the moons and these are all
    // in reach, and the part of the flight at each such moon is turned to where its station then is.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Those stations as one build read them.</summary>
        internal sealed class StationsAtMoons
        {
            /// <summary>One for each dock, with the readings in the same order.</summary>
            internal readonly List<MoonTour.StationStop> Stops = new List<MoonTour.StationStop>();
            internal readonly List<StationLockResult> Docks = new List<StationLockResult>();
            /// <summary>No flight finds them in place together: it is timed to its moons alone.</summary>
            internal bool AreNeverTogether;
            /// <summary>What they were read from: a supply route whose station was moved goes on by the recorded one.</summary>
            internal IBodyInfo Bodies;
            /// <summary>When each of <see cref="Docks"/> was flown.</summary>
            internal readonly List<double> DockUTs = new List<double>();
            /// <summary>The room for the waits of launches that wait docked at these stations, where the time between two launches of
            /// a ship has to grow for it: they are worked out again with that room. 0 for none.</summary>
            internal double RoomToWaitDocked;
            /// <summary>Set until the launches are worked out again because of that.</summary>
            internal bool AskAgain;
            /// <summary>Set when that room could not be had, or no docked wait leads to all of them: they are not asked for.</summary>
            internal bool NeverWaitDocked;
        }

        // For the launch day, which the longer time between two launches may cost.
        private const double ShortOfRoomShare = 0.02;

        /// <summary>
        /// Has the launches of a flight whose stations round several moons are not all in place at every window wait docked at
        /// each of them until the next one is (<see cref="MoonsArrivalAim.TryWaitDocked"/>). Null when they do, or when that is
        /// not for this flight: <paramref name="waits"/> tells which. A reason when they have to be worked out again.
        /// </summary>
        private static string DecideDockedWaits(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, MoonsArrivalAim aimed, in MoonTrip trip,
            IReadOnlyList<MoonTrip.Piece> pieces, IBodyInfo bodies, double windowSeconds, out bool waits)
        {
            waits = false;
            StationsAtMoons stations = request.StationsAtMoons;
            if (stations?.AskAgain == true)
                return "docked-waits-need-another-reading";
            double nowUT = BuildClock(request.Mission, request.Bodies), roomBefore = 0.0;
            List<MoonsArrivalAim.DockedFlight> before = stations == null ? null
                : StationLaunchCommitment.DockedShipsOf(request.Mission.Id, nowUT, out roomBefore);
            if (stations == null || stations.NeverWaitDocked || !request.Settings.WaitsDockedAtItsMoons || stations.Stops.Count < 2
                // Asked before there is more room: with it, a longer wait at the planet's edge might do.
                || !(stations.RoomToWaitDocked > 0.0) && before.Count == 0 && aimed.FindsAllStationsAlways(LongestSearchSeconds, windowSeconds))
                return null;
            List<MoonsArrivalAim.Stay> stays = StaysAtMoons(stations, trip, pieces, bodies, out string reason);
            double room = RoomToWaitDocked(request, unit) - LandingTurnHold.HoldSnapSeconds;
            if (stays?.Count == 0)
                reason = "the flight goes on to no other moon from its stations";
            if (reason != null || !aimed.TryWaitDocked(stays, out reason))
                return NotDocked(request, reason);
            if (stations.RoomToWaitDocked > 0.0)
            {
                // Not in a trial without room to wait, nor for a flight that starts at a moon and keeps its own launches.
                if (!(room >= stations.RoomToWaitDocked))
                    return "no-room-to-wait-docked";
                aimed.DockedRoomSeconds = room;
                aimed.RoomAskedForSeconds = stations.RoomToWaitDocked;
            }
            else
            {
                int most = Math.Max(0, GhostPlayback.MaxOverlapMissionInstances - (int)Math.Round(unit.CadenceSeconds / windowSeconds));
                int more = aimed.WindowsToWaitDocked(room, LongestSearchSeconds, windowSeconds, most);
                // Ships that wait docked are under way: the flight goes on so, with no fewer ships.
                if (more < 0 && before.Count > 0)
                {
                    more = 0;
                    aimed.DockedRoomSeconds = room;
                }
                if (more < 0)
                {
                    aimed.WaitAtTheEdgeAlone();
                    stations.NeverWaitDocked = true;
                    return NotDocked(request, "no wait leads to all stations at most windows");
                }
                double needs = Math.Max(more > 0 ? room + (more - ShortOfRoomShare) * windowSeconds : 0.0, before.Count > 0 ? roomBefore : 0.0);
                if (needs > room)
                {
                    stations.RoomToWaitDocked = needs;
                    stations.AskAgain = true;
                    return "needs-room-to-wait-docked";
                }
            }
            aimed.KeepShipsUnderWay(before, request.SpanStartUT, unit.RecordedArrivalUT, request.SpanEndUT, windowSeconds, nowUT);
            waits = true;
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "docked-waits|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' waits docked at the stations round {string.Join(",", stays.ConvertAll(s => s.Moon))} " +
                    $"until the next one is in place: up to {aimed.DockedRoomSeconds.ToString("F0", CultureInfo.InvariantCulture)}s in all", 60.0);
            return null;
        }

        // When a build asks, by the game's clock; not a number where nothing can tell.
        private static double BuildClock(Mission mission, IBodyInfo bodies)
            => mission.RouteLadderBuildUT > 0.0 ? mission.RouteLadderBuildUT : (bodies as ILaunchClock)?.NowUT ?? double.NaN;

        // Once with the room its docked waits need, and once without those where that room could not be had.
        private static void ChooseLaunchesWithDockedWaits(
            ref LaunchPlanRequest request, in LaunchPlanRequest read, Mission mission, LaunchPlan asRecorded, out LaunchPlan launch)
        {
            StationsAtMoons stations = read.StationsAtMoons;
            stations.AskAgain = false;
            request = read;
            ChooseLaunches(ref request, mission, asRecorded, out launch);
            if ((launch.Reaim?.MoonAim as MoonsArrivalAim)?.DockedStays != null)
                return;
            NotDocked(request, "the time between two launches does not grow");
            stations.NeverWaitDocked = true;
            stations.RoomToWaitDocked = 0.0;
            request = read;
            ChooseLaunches(ref request, mission, asRecorded, out launch);
        }

        private static string NotDocked(in LaunchPlanRequest request, string reason)
        {
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "docked-waits|" + request.Mission.Id + "|" + reason,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' does not wait docked at its stations round several moons: {reason}", 60.0);
            return null;
        }

        // The stays at whose end the ship waits docked for the next moon and its station: at every station but the last, and
        // there too when the flight goes on to another moon. Null with a reason when something else of the flight is drawn
        // round that planet then: it would have to go on with a wait of its own behind it. Pure but for the reads of the stations.
        private static List<MoonsArrivalAim.Stay> StaysAtMoons(
            StationsAtMoons stations, in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, IBodyInfo bodies, out string reason)
        {
            reason = null;
            var stays = new List<MoonsArrivalAim.Stay>();
            var geometry = (IStationGeometrySource)stations.Bodies;
            string planet = trip.PlanetName;
            for (int i = 0; i < stations.Stops.Count; i++)
            {
                MoonTour.StationStop stop = stations.Stops[i];
                double dockUT = stations.DockUTs[i], leaveUT = stop.LeaveUT;
                if (!(leaveUT > dockUT) || !Array.Exists(trip.ShipCrossings, c => c.UT > leaveUT && c.To != planet))
                    continue;
                TrajectoryMath.BoundaryFrame.BodyRotation? body = geometry.BodyRotationOf(stop.Moon);
                if (!body.HasValue || !stop.Live.Found)
                {
                    reason = "the orbit of the station round " + stop.Moon + " is not known";
                    return null;
                }
                double lap = stations.Docks[i].Match.PeriodSeconds;
                DockedStay docked = DockedStay.TryRead(
                    pieces, dockUT, leaveUT, ClimbStayOrbit.Of(stop.Live.Elements, -stop.BiasSeconds, dockUT, leaveUT), stop.Moon, null, out reason,
                    at => at == planet || bodies.ReferenceBodyName(at) == planet);
                LowOrbitWait orbit = docked == null ? null : LowOrbitWait.AtTheEndOf(docked.Last, docked.Ship, body.Value.GravParameter, lap);
                if (orbit == null)
                {
                    reason = "the stay at the station round " + stop.Moon + ": " + (reason ?? "its orbit does not propagate");
                    return null;
                }
                stays.Add(new MoonsArrivalAim.Stay
                {
                    Moon = stop.Moon, LeaveUT = docked.LeaveUT, RecordingId = docked.RecordingId, StayOrbit = docked.StayOrbit, LapSeconds = lap, ReadShare = orbit.ReadShare, Body = body.Value,
                });
            }
            return stays;
        }

        // A route is not timed to stations that no window within so long finds together, about 20 Kerbin years.
        private const double LongestSearchSeconds = 20.0 * 9203545.0;

        /// <summary>
        /// The docks with stations in orbit round moons of another planet, for a flight that visits several of them; null for
        /// none. One that is not where the flight met it is read as recorded (<see cref="StationsAsFlown"/>): a loop goes on
        /// with a ghost of it, and a supply route holds and keeps its launches (<see cref="HoldByMoonStations"/>). A route sends
        /// no ship that would miss one, so it is not timed to stations that too few windows find together
        /// (<see cref="MoonsArrivalAim.FindsAllStationsWithin"/>). Pure apart from the reads of the stations.
        /// </summary>
        private static StationsAtMoons ReadStationsAtMoons(in LaunchPlanRequest request)
        {
            if (request.Settings.FollowsEarlierRules || request.ForceFaithful || !(request.Bodies is IMoonOrbitSource)
                || !(request.Bodies is IStationGeometrySource))
                return null;
            LaunchPlanRequest by = request;
            List<StationLockFocus> flown = StationsAsFlown.DocksOf(
                by.ReadTrip ?? by.Trip, by.Tree, by.MemberWindowByIndex, by.Committed);
            StationsAtMoons read = ReadStationsAtMoons(by, flown, out bool away);
            if (!away || request.Settings.ReadsStationsAsFlown)
                return read;
            by = WithStationsInTheirRecordedPlace(by);
            return ReadStationsAtMoons(by, flown, out _);
        }

        // away: one of them is not where the flight met it.
        private static StationsAtMoons ReadStationsAtMoons(in LaunchPlanRequest request, List<StationLockFocus> flown, out bool away)
        {
            away = false;
            var geometry = (IStationGeometrySource)request.Bodies;
            var found = new StationsAtMoons { Bodies = request.Bodies };
            var stations = new List<StationLockFocus>();
            foreach (StationLockFocus focus in flown)
            {
                StationLockResult dock = StationOriginLock.ReadDock(
                    focus, "the dock round the moon did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed, geometry);
                if (!dock.HaveMeeting || StationLoopCancel.IsGroundMeeting(dock.Candidate)
                    || !IsAnotherPlanet(request.Bodies.ReferenceBodyName(dock.Meeting.BodyName), request))
                    continue;
                away |= dock.Match.Class != StationOrbitClass.Match;
                // Only a ship whose approach was recorded beside the station moves across to it.
                LoopStationApproachPlan approach = StationApproachPlanBuilder.TryBuildLater(
                    dock, found.Docks.Count + 1, null, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
                if (AddTourStop(found.Stops, stations, dock, focus,
                        approach?.Mode == StationApproachMode.LiveApproach ? dock.LeadSeconds : 0.0, geometry))
                {
                    found.Docks.Add(dock);
                    found.DockUTs.Add(focus.DockUT);
                }
            }
            // The ship leaves from the station and has to get back onto its own path: farther off it would jump there.
            MissionTrip trip = request.ReadTrip ?? request.Trip;
            for (int i = 0; trip != null && i < found.Stops.Count; i++)
            {
                MoonTour.StationStop stop = found.Stops[i];
                double dockUT = found.DockUTs[i];
                int at = trip.Stops.FindIndex(s => !s.OnGround && Math.Abs(s.DockUT - dockUT) < 1.0);
                if (at < 0 || !(trip.Stops[at].UndockUT > dockUT))
                    continue;
                stop.LeaveUT = trip.Stops[at].UndockUT;
                stop.BiasSeconds = found.Docks[i].Match.BiasSeconds;
                stop.LeaveGapMeters = StationLeaveBlend.MaxGapAtLeaveMeters;
                found.Stops[i] = stop;
            }
            return found.Docks.Count > 0 ? found : null;
        }

        // The stations `aimed` can have in place, for the plan.
        private static StationMetNext[] MetAtTheMoons(in LaunchPlanRequest request, MoonsArrivalAim aimed)
        {
            var met = new Dictionary<int, StationMetNext>();
            StationsAtMoons read = request.StationsAtMoons;
            LaunchPlanRequest by = request;
            by.Bodies = read?.Bodies ?? request.Bodies;
            for (int i = 0; read != null && i < read.Stops.Count; i++)
                if (aimed.StationsMet.Contains(read.Stops[i].Station) && !met.ContainsKey(read.Stops[i].Station))
                    met.Add(read.Stops[i].Station, new StationMetNext
                    {
                        Pid = read.Docks[i].Candidate.StationPid,
                        Recordings = RecordingsOf(read.Docks[i].Candidate.StationPid, read.Docks[i].Candidate.StationGuid, request.Committed),
                        AsRecorded = read.Docks[i].AsRecorded,
                        Lap = LapToTurnTo(by, read.Docks[i], true),
                        LateSeconds = -read.Docks[i].Match.BiasSeconds,
                    });
            if (met.Count == 0)
                return null;
            aimed.StationPids = new Dictionary<uint, int>();
            foreach (KeyValuePair<int, StationMetNext> station in met)
                aimed.StationPids[station.Value.Pid] = station.Key;
            return met.Values.ToArray();
        }

        // The station round the one moon every launch is timed to.
        private static StationMetNext MetAtTheMoon(in LaunchPlanRequest request, in StationLockResult dock)
            => new StationMetNext
            {
                Pid = dock.Candidate.StationPid,
                Recordings = RecordingsOf(dock.Candidate.StationPid, dock.Candidate.StationGuid, request.Committed),
                InPlaceAtEveryLaunch = true,
                Lap = LapToTurnTo(request, dock, true),
                LateSeconds = -dock.Match.BiasSeconds,
            };

        private static List<StationLockResult> DocksMetAtTheMoons(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (launch.DockAtTheMoon != null)
                return launch.DockAtTheMoon;
            StationMetNext[] met = launch.Reaim?.MoonStations;
            return met == null ? new List<StationLockResult>()
                : request.StationsAtMoons.Docks.FindAll(d => Array.Exists(met, s => s.Pid == d.Candidate.StationPid));
        }

        // A supply route waits while one of them is not on its orbit, and is built again when one leaves it or comes back.
        private static void HoldByMoonStations(in LaunchPlanRequest request, LaunchPlan launch)
        {
            List<StationLockResult> docks = DocksMetAtTheMoons(request, launch);
            if (docks.Count == 0 || launch.DockAtTheMoon != null || request.Settings.ReadsStationsAsFlown)
                return;
            // As they are now, not as recorded.
            var now = (IStationGeometrySource)request.Bodies;
            HoldByEveryDock(request, docks.ConvertAll(d =>
            {
                d.Match = StationOrbitMatch.Classify(
                    d.Meeting, d.Candidate.StationGuid, now.ReadStationOrbit(d.Candidate.StationPid, d.Candidate.StationGuid));
                d.AsRecorded = false;
                d.State = d.Match.Class == StationOrbitClass.Match ? StationLockState.NoConstraint : StationLockState.NotMatched;
                return d;
            }));
        }
    }
}
