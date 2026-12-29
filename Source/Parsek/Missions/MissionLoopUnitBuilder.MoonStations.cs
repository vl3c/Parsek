using System;
using System.Collections.Generic;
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
            var dockUTs = new List<double>();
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
                    dockUTs.Add(focus.DockUT);
                }
            }
            // The ship leaves from the station and has to get back onto its own path: farther off it would jump there.
            MissionTrip trip = request.ReadTrip ?? request.Trip;
            for (int i = 0; trip != null && i < found.Stops.Count; i++)
            {
                MoonTour.StationStop stop = found.Stops[i];
                double dockUT = dockUTs[i];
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
