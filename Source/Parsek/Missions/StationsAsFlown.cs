using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The stations of a looped mission, as its flight knows them. A loop replays recorded ghosts, and a
    // station the flight met is part of what was recorded: the player may continue that station at the tip
    // of its recordings, and that never changes the replay. So the real station is asked one thing: is it
    // still on the orbit its recording left it on (StationOrbitMatch)? Then it is the continuation of its
    // own ghost, the loop is timed by it and docks with it, and no second station is drawn beside it. When
    // it was moved, is gone or cannot be read, the loop goes on by the RECORDED orbit of that station and is
    // drawn with recorded ghosts alone. Nothing waits, stops or is announced.
    //
    // A supply route is the opposite case by design: it sends its ghost to the real station, whose tanks the
    // player uses, so its build reads the live station and the route waits while that one is moved
    // (LaunchSettings.ReadsStationsAsFlown is off for it).
    //
    // This is the one place a loop's build reads a live station: everything after it in
    // MissionLoopUnitBuilder is handed this source in place of the live one.

    /// <summary>
    /// The body and station source one build of a looped mission reads
    /// (<see cref="LaunchSettings.ReadsStationsAsFlown"/>). Bodies are the live ones. A station the mission
    /// meets in orbit is answered as live while the live one matches every meeting the loop is timed by,
    /// else as recorded (<see cref="StationLiveOrbit.AsRecorded"/>). Any other vessel is answered as live.
    /// </summary>
    internal sealed class StationsAsFlown : IBodyInfo, IStationGeometrySource, IMoonOrbitSource, IBodyOrbitLimitsSource, Reaim.ITourBodies, ILaunchClock
    {
        // The orbits tried from the newest back, each a search round the orbit.
        private const int MaxOrbitsTried = 64;

        // Real seconds between two log lines of one station in one state: a loaded one can flicker at the limit.
        private const double LogSpacingSeconds = 10.0;

        private sealed class Station
        {
            public uint Pid;
            public string Guid;
            public readonly List<StationMeetingCandidate> Candidates = new List<StationMeetingCandidate>();
            public readonly List<StationMeetingPoint> Meetings = new List<StationMeetingPoint>();
            public StationLiveOrbit Answer;
            // How the real one stood to its meetings, and where a recorded orbit was read; for the log.
            public StationMeetingPoint JudgedBy;
            public StationOrbitMatchResult Match;
            public string From;
            public bool IsShipThatLeft;
        }

        private readonly IBodyInfo bodies;
        private readonly IStationGeometrySource live;
        private readonly RecordingTree tree;
        private readonly IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows;
        private readonly IReadOnlyList<Recording> committed;
        private readonly List<Station> stations = new List<Station>();
        private readonly Mission mission;
        private readonly MissionTrip read;
        private readonly bool betweenStations;
        private readonly bool leavesDrifting;
        private readonly bool asLeft;
        private double readUT;

        private StationsAsFlown(
            Mission mission, RecordingTree tree, MissionTrip trip, MissionTrip read,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodies, IStationGeometrySource live, bool leavesDrifting = false, bool asLeft = false)
        {
            this.leavesDrifting = leavesDrifting;
            this.asLeft = asLeft;
            this.mission = mission;
            this.tree = tree;
            this.windows = windows;
            this.committed = committed;
            this.bodies = bodies;
            this.live = live;
            this.read = read;
            // The meetings the build times the loop by. The destination's first: where one orbit cannot be on
            // all of them, that is the one it is taken from.
            betweenStations = trip != null;
            if (trip != null)
            {
                AddDock(trip.LockFocus);
                AddUndock(trip);
                AddDock(trip.NextFocus);
                for (int i = trip.WayOnIndex; i >= 0 && i < trip.Stops.Count; i++)
                    if (!trip.Stops[i].OnGround)
                        AddDock(trip.FocusAt(trip.Stops[i].DockUT));
            }
            else
            {
                // A base on the ground is no station to be timed by (StationPhaseLock.Apply picks the same dock).
                List<StationMeetingCandidate> docks = StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed);
                int first = docks.FindIndex(d => !StationLoopCancel.IsGroundMeeting(d));
                if (first >= 0)
                    Add(docks[first]);
            }
            if (trip == null && read != null && FliesRoundTheSun())
            {
                // Between planets the ship leaves one station and docks with another, each timed on its own.
                AddUndock(read.FromFirstStation());
                foreach (StationLockFocus dock in DocksOf(read, tree, windows, committed))
                    AddDock(dock);
            }
            for (int i = 0; i < stations.Count; i++)
                Judge(stations[i]);
        }

        /// <summary>The live stations, wherever they are.</summary>
        internal IStationGeometrySource RealOnes => live;

        public double NowUT => bodies is ILaunchClock clock ? clock.NowUT : double.NaN;

        /// <summary>
        /// The source a build of <paramref name="mission"/> reads its stations from: itself for a mission that
        /// reads the live ones (<paramref name="settings"/>) and for a source with no stations in it, else the
        /// stations as the flight knows them. <paramref name="trip"/> is the one its launches are timed by, null for
        /// none; <paramref name="read"/> the one read from the flight.
        /// </summary>
        internal static IBodyInfo For(
            Mission mission, in LaunchSettings settings, RecordingTree tree, MissionTrip trip, MissionTrip read,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, bool leavesDrifting = false)
        {
            if (!settings.ReadsStationsAsFlown || !(bodyInfo is IStationGeometrySource live)
                || tree == null || windows == null || committed == null)
                return bodyInfo;
            return new StationsAsFlown(mission, tree, trip, read, windows, committed, bodyInfo, live, leavesDrifting);
        }

        /// <summary>The stations of <paramref name="read"/> as a loop has them, for a build that reads the live ones: the
        /// launches of a supply route that waits for a station go on by the recorded one
        /// (docs/dev/route-and-loop-rules.md section 9), so none is lost when it is back in time.</summary>
        internal static IStationGeometrySource InPlaceOf(
            Mission mission, RecordingTree tree, MissionTrip read,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodies)
            => new StationsAsFlown(mission, tree, null, read, windows, committed, bodies, (IStationGeometrySource)bodies);

        /// <summary>The same with each station judged by every meeting <paramref name="trip"/> has with it: the real one where it is in
        /// its place at all of them.</summary>
        internal static StationsAsFlown InPlaceOfTheMoved(
            Mission mission, RecordingTree tree, MissionTrip trip, MissionTrip read,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodies)
            => new StationsAsFlown(mission, tree, trip, read, windows, committed, bodies, (IStationGeometrySource)bodies);

        internal bool ReadsAnyAsRecorded => stations.Exists(s => s.Answer.AsRecorded);

        /// <summary>Every station <paramref name="trip"/> meets where its recordings left it, wherever the real one is: for a
        /// choice that is the same whatever becomes of the stations.</summary>
        internal static StationsAsFlown AllAsLeft(
            Mission mission, RecordingTree tree, MissionTrip trip, MissionTrip read,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodies)
            => new StationsAsFlown(mission, tree, trip, read, windows, committed, bodies, (IStationGeometrySource)bodies, asLeft: true);

        /// <summary>Logs what the build judged and notes the meetings for the rebuild signature: a station that leaves its
        /// recorded orbit, comes back or is found again builds the loop once more.</summary>
        internal static void Remember(Mission mission, IBodyInfo bodyInfo, bool log)
        {
            var known = bodyInfo as StationsAsFlown;
            var judged = new List<StationLockResult>();
            for (int s = 0; known != null && s < known.stations.Count; s++)
            {
                if (log)
                    known.Log(known.stations[s]);
                for (int m = 0; m < known.stations[s].Meetings.Count; m++)
                    judged.Add(new StationLockResult
                    {
                        State = StationLockState.NoConstraint,
                        HaveCandidate = true,
                        Candidate = new StationMeetingCandidate { StationPid = known.stations[s].Pid, StationGuid = known.stations[s].Guid },
                        HaveMeeting = true,
                        Meeting = known.stations[s].Meetings[m],
                    });
            }
            StationLockMemo.RememberFlown(mission?.Id, judged, known);
        }

        /// <summary>The docks with a station in orbit, in order: the stops of the trip read from the flight, else its docks
        /// with vessels of other flights.</summary>
        internal static List<StationLockFocus> DocksOf(
            MissionTrip read, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            var docks = new List<StationLockFocus>();
            if (read != null && read.Stops.Count > 0)
            {
                foreach (MissionTripStop stop in read.Stops)
                    docks.Add(read.FocusAt(stop.DockUT));
                docks.RemoveAll(d => !d.IsSet);
            }
            else
                foreach (StationMeetingCandidate dock in StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed))
                    docks.Add(new StationLockFocus { StationPid = dock.StationPid, StationGuid = dock.StationGuid, DockUT = dock.UT });
            return docks;
        }

        /// <summary>The stations the last build of a loop read as recorded; null for none.</summary>
        internal static uint[] ReadAsRecorded(string missionId)
        {
            List<Station> known = (StationLockMemo.FlownSource(missionId) as StationsAsFlown)?.stations;
            List<Station> away = known?.FindAll(s => s.Answer.AsRecorded);
            return away?.Count > 0 ? away.ConvertAll(s => s.Pid).ToArray() : null;
        }

        // ------------------------------------------------------------------ the meetings

        private void AddDock(in StationLockFocus focus)
        {
            if (focus.IsSet && StationMeetingDiagnostic.TryFindFocusedStation(
                    tree, windows, committed, focus, out StationMeetingCandidate candidate, out StationMeetingCandidate dock, out _, out _))
            {
                Add(candidate, focus.StationPid, focus.StationGuid);
                // An approach run carries no docked stack: its orbit is one the recorded one may be read from.
                AddRecordings(focus.StationPid, focus.StationGuid, dock);
            }
        }

        private bool FliesRoundTheSun()
        {
            foreach (int index in windows.Keys)
                foreach (OrbitSegment orbit in (index >= 0 && index < committed.Count ? committed[index]?.OrbitSegments : null)
                         ?? new List<OrbitSegment>())
                    if (!string.IsNullOrEmpty(orbit.bodyName)
                        && Reaim.OrbitArrivalTurn.IsSystemRoot(orbit.bodyName, bodies.ReferenceBodyName))
                        return true;
            return false;
        }

        private void AddUndock(MissionTrip trip)
        {
            StationLockResult start = StationOriginLock.ReadMeeting(trip, tree, windows, live);
            if (start.HaveMeeting)
                Add(start.Candidate);
        }

        private Station Add(in StationMeetingCandidate candidate) => Add(candidate, candidate.StationPid, candidate.StationGuid);

        private Station Add(in StationMeetingCandidate candidate, uint pid, string guid)
        {
            if (pid == 0 || StationLoopCancel.IsGroundMeeting(candidate) || IsBase(pid, guid)
                || !StationMeetingDiagnostic.TryReadMeetingPoint(candidate, tree, windows, committed, live, out StationMeetingPoint meeting))
                return null;
            Station station = Find(pid, guid);
            if (station == null)
                stations.Add(station = new Station { Pid = pid, Guid = guid });
            if (string.IsNullOrEmpty(station.Guid))
                station.Guid = guid;
            station.Candidates.Add(candidate);
            for (int i = 0; i < station.Meetings.Count; i++)
                if (station.Meetings[i].UT == meeting.UT && station.Meetings[i].Source == meeting.Source)
                    return station;
            station.Meetings.Add(meeting);
            return station;
        }

        // A base the ship comes straight down onto, or lifts off from, is met in the air: its trip knows that it stood on
        // the ground. It has no orbit to be off, so its real one is never "moved".
        private bool IsBase(uint pid, string guid)
            => read != null && read.Stops.Exists(s => s.OnGround && s.Station.Is(pid, guid))
                && !read.Stops.Exists(s => !s.OnGround && s.Station.Is(pid, guid));

        private void AddRecordings(uint pid, string guid, in StationMeetingCandidate dock)
            => Find(pid, guid)?.Candidates.Add(dock);

        private Station Find(uint pid, string guid)
        {
            for (int i = 0; i < stations.Count; i++)
                if (MissionPeriodicity.IsSameAnchorIdentity(stations[i].Pid, stations[i].Guid, pid, guid))
                    return stations[i];
            return null;
        }

        // ------------------------------------------------------------------ the judgement

        // The station a caller asks for, null for a vessel this flight does not meet in orbit. One it only flew
        // beside (no dock) is known by the section recorded relative to it, which the caller's pid names.
        private Station Known(uint pid, string guid)
        {
            Station station = Find(pid, guid);
            if (station == null)
            {
                if (pid == 0 || !StationMeetingDiagnostic.TryFindStation(tree, windows, committed, pid, out StationMeetingCandidate beside)
                    || beside.Origin != StationMeetingOrigin.RelativeSection
                    || (station = Add(beside, pid, guid)) == null)
                    return null;
                Judge(station);
            }
            return station;
        }

        /// <summary>
        /// The one meeting the lock times this flight by (<see cref="StationPhaseLock.Apply"/>), known only once
        /// its constraints are read: a station flown beside and docked with is judged by that one alone, so a
        /// second reading of the same meeting cannot take a station that is in place off the loop. A flight between
        /// stations has all its meetings from the start.
        /// </summary>
        internal void JudgeBy(in StationMeetingCandidate candidate, in StationMeetingPoint meeting)
        {
            Station station = betweenStations ? null : Find(candidate.StationPid, candidate.StationGuid);
            if (station == null || (station.Meetings.Count == 1
                && station.Meetings[0].UT == meeting.UT && station.Meetings[0].Source == meeting.Source))
                return;
            station.Meetings.Clear();
            station.Meetings.Add(meeting);
            station.Candidates.Add(candidate);
            Judge(station);
        }

        private void Judge(Station station)
        {
            StationLiveOrbit now = ReadLive(station);
            NoteReadUT(now.ReadUT);
            bool inPlace = !asLeft;
            for (int m = 0; m < station.Meetings.Count && inPlace; m++)
            {
                station.JudgedBy = station.Meetings[m];
                station.Match = StationOrbitMatch.Classify(station.JudgedBy, station.Guid, now);
                inPlace = station.Match.Class == StationOrbitClass.Match;
            }
            inPlace &= !leavesDrifting || !IsAwayLater(station, now);
            station.From = null;
            station.Answer = inPlace ? now : AsRecorded(station, out station.From);
        }

        /// <summary>
        /// True when a pushed station that is in place where the flight docks with it first is so far on or behind by the time the flight
        /// leaves it, or docks with it again without having left its planet or moon, that no coast joins the flown path from there: it goes
        /// round in another time than recorded, and a few minutes on each lap add up over a long stay.
        /// </summary>
        internal static bool DriftsAway(IBodyInfo bodyInfo)
            => bodyInfo is StationsAsFlown known && known.stations.Exists(s => !s.Answer.AsRecorded && known.IsAwayLater(s, s.Answer));

        private bool IsAwayLater(Station station, in StationLiveOrbit now)
        {
            if (read == null || !(now.Elements.semiMajorAxis > 0.0))
                return false;
            double firstUT = double.NaN, first = double.NaN, reach = station.Match.MoveLimitMeters;
            foreach (MissionTripStop stop in read.Stops)
            {
                if (stop.OnGround || !stop.Station.Is(station.Pid, station.Guid))
                    continue;
                double met = BiasAtDock(station, stop.DockUT, now);
                if (double.IsNaN(first) || !StaysAt(now.Elements.bodyName, firstUT, stop.DockUT))
                {
                    first = met;
                    firstUT = stop.DockUT;
                }
                double left = StationOriginLock.BiasWhenLeft(station.Pid, station.Guid, stop.UndockUT, tree, windows, live);
                if (IsAway(met - first, reach, now) || IsAway(left - first, reach, now))
                    return true;
            }
            return false;
        }

        // How many seconds of its lap it is ahead of the recording at a dock; not a number where that is not told.
        private double BiasAtDock(Station station, double dockUT, in StationLiveOrbit now)
            => StationMeetingDiagnostic.TryFindFocusedStation(
                    tree, windows, committed, read.FocusAt(dockUT), out StationMeetingCandidate candidate, out _, out _, out _)
                && StationMeetingDiagnostic.TryReadMeetingPoint(candidate, tree, windows, committed, live, out StationMeetingPoint meeting)
                ? StationOrbitMatch.Classify(meeting, station.Guid, now).BiasSeconds : double.NaN;

        // The share of the reach of a push that a coast after the undock still joins the flown path from (measured on the flights of
        // LoopRules/ForgedFlights.cs: 24 km round the Mun joins, 52 km round Duna does not).
        private const double JoinsWithinReaches = 3.0;

        private static bool IsAway(double gainedSeconds, double reachMeters, in StationLiveOrbit now)
        {
            double a = now.Elements.semiMajorAxis, lap = 2.0 * Math.PI * Math.Sqrt(a * a * a / now.BodyGravParameter);
            return Math.Abs(Math.IEEERemainder(gainedSeconds, lap)) / lap * 2.0 * Math.PI * a > JoinsWithinReaches * reachMeters;
        }

        // Nothing the flight does between the two times is in the space of another body.
        private bool StaysAt(string body, double fromUT, double untilUT)
        {
            foreach (int index in windows.Keys)
                foreach (OrbitSegment orbit in (index >= 0 && index < committed.Count ? committed[index]?.OrbitSegments : null) ?? new List<OrbitSegment>())
                    if (orbit.startUT > fromUT && orbit.startUT < untilUT && !string.IsNullOrEmpty(orbit.bodyName) && orbit.bodyName != body)
                        return false;
            return true;
        }

        // The real station. A flight that begins docked at one and only leaves it is told as the meeting of that stack with
        // the ship that parted from it, by the ship's own identity, and that ship is no station: the one it left is.
        private StationLiveOrbit ReadLive(Station station)
        {
            StationLockFocus start = read != null && !read.StartOnGround ? read.StartFocus : StationLockFocus.None;
            station.IsShipThatLeft = start.IsSet && !MissionPeriodicity.IsSameAnchorIdentity(start.StationPid, start.StationGuid, station.Pid, station.Guid)
                && station.Meetings.TrueForAll(m => Math.Abs(m.UT - start.DockUT) <= StationOriginLock.UndockMatchSeconds);
            if (!station.IsShipThatLeft)
                return live.ReadStationOrbit(station.Pid, station.Guid);
            StationLiveOrbit now = live.ReadStationOrbit(start.StationPid, start.StationGuid);
            now.LaunchGuid = station.Guid;
            return now;
        }

        private void Log(Station station)
        {
            var ic = CultureInfo.InvariantCulture;
            StationLiveOrbit answer = station.Answer;
            ParsekLog.InfoRateLimited("Mission",
                "station-of-a-loop|" + mission.Id + "|" + station.Pid.ToString(ic) + "|" + (station.From ?? "in-place"),
                $"Station of a loop: mission='{mission.Name}' station={station.Pid.ToString(ic)} " +
                $"name='{answer.VesselName ?? "?"}' inPlace={(answer.AsRecorded ? "false" : "true")} " +
                StationLoopCancel.FormatMatch(station.Match, true, station.JudgedBy) +
                (!answer.AsRecorded ? " -> the loop flies to the real one"
                    : station.From == "loop" ? " -> it came along with the ship: nothing to wait for"
                    : !answer.Found ? " -> no recorded orbit of it: the loop is not timed by it"
                    : $" -> the loop flies to the recorded one (from={station.From} " +
                        $"sma={answer.Elements.semiMajorAxis.ToString("F1", ic)} " +
                        $"epoch={answer.Elements.epoch.ToString("F2", ic)})"),
                LogSpacingSeconds);
        }

        // A clock the station's own reading does not carry (it is gone) is read off any other station.
        private void NoteReadUT(double ut)
        {
            if (ut > readUT)
                readUT = ut;
        }

        private StationLiveOrbit AsRecorded(Station station, out string from)
        {
            OrbitSegment orbit = default(OrbitSegment);
            from = "loop";
            bool found = !CameAlong(station) && TryRecordedOrbit(station, out orbit, out from);
            StationLiveOrbit answer = Reading(orbit);
            answer.Found = found;
            answer.AsRecorded = true;
            answer.LaunchGuid = station.Guid;
            answer.VesselName = NameOf(station);
            return answer;
        }

        // A vessel that parted from the ship on a flight to another body and is replayed up to their meeting there
        // (the ship a lander comes back to) is drawn on the ship's own clock and turned with it. Its recorded orbit
        // is then not where the loop has it, and there is nothing to wait for. Round the body the loop starts from
        // nothing is turned away from that orbit, and it keeps the launches the real one gave.
        private bool CameAlong(Station station)
        {
            Recording first = null;
            double firstUT = double.PositiveInfinity;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> w in windows)
                if (w.Value.StartUT < firstUT && w.Key >= 0 && w.Key < committed.Count && committed[w.Key]?.Points?.Count > 0)
                {
                    first = committed[w.Key];
                    firstUT = w.Value.StartUT;
                }
            if (first == null || station.Meetings.Count == 0 || first.Points[0].bodyName == station.Meetings[0].BodyName)
                return false;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> w in windows)
            {
                Recording rec = w.Key >= 0 && w.Key < committed.Count ? committed[w.Key] : null;
                if (rec == null || rec.IsDebris || !MissionPeriodicity.IsSameAnchorIdentity(
                        station.Pid, station.Guid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    continue;
                foreach (StationMeetingCandidate c in station.Candidates)
                    if (c.Carrier != null && w.Value.StartUT < c.UT - 1.0 && w.Value.EndUT > c.UT - 1.0
                        && Before(rec).Overlaps(Before(c.Carrier)))
                        return true;
            }
            return false;
        }

        // The recordings a recording goes on from, back to the launch.
        private HashSet<string> Before(Recording of)
        {
            var before = new HashSet<string>(StringComparer.Ordinal);
            var open = new Stack<Recording>();
            for (Recording rec = of; rec != null; rec = open.Count > 0 ? open.Pop() : null)
            {
                foreach (Recording earlier in tree.Recordings.Values)
                    if (rec.IsChainRecording && earlier.ChainId == rec.ChainId && earlier.ChainIndex < rec.ChainIndex
                        && before.Add(earlier.RecordingId))
                        open.Push(earlier);
                BranchPoint start = tree.BranchPoints.Find(b => b.Id != null && b.Id == rec.ParentBranchPointId);
                foreach (string id in start?.ParentRecordingIds ?? new List<string>())
                    if (tree.Recordings.TryGetValue(id, out Recording parent) && before.Add(id))
                        open.Push(parent);
            }
            return before;
        }

        private StationLiveOrbit Reading(in OrbitSegment orbit)
        {
            var reading = new StationLiveOrbit { Found = true, Packed = true, Elements = orbit };
            if (string.IsNullOrEmpty(orbit.bodyName))
                return reading;
            reading.BodyGravParameter = bodies.GravParameter(orbit.bodyName);
            reading.BodyRadius = bodies.Radius(orbit.bodyName);
            if (bodies is IBodyOrbitLimitsSource limits && limits.TryGetOrbitLimits(orbit.bodyName, out BodyOrbitLimits body))
            {
                reading.BodyHasAtmosphere = body.HasAtmosphere;
                reading.BodyAtmosphereDepth = body.AtmosphereDepth;
            }
            return reading;
        }

        /// <summary>
        /// The orbit the recordings left the station on: the latest they have of it (the one a recording ends on, or
        /// a coast in it) that passes every meeting the loop is timed by. An untouched live station is on that very
        /// orbit, so moving it moves no launch, and what a later flight recorded of it somewhere else is not read.
        /// Without one, the orbit through the first meeting's own recorded place and velocity.
        /// </summary>
        private bool TryRecordedOrbit(Station station, out OrbitSegment orbit, out string from)
        {
            var orbits = new List<OrbitSegment>();
            var read = new HashSet<Recording>();
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && !committed[i].IsDebris && !IsReplaced(committed[i])
                    && MissionPeriodicity.IsSameAnchorIdentity(
                        station.Pid, station.Guid, committed[i].VesselPersistentId, committed[i].RecordedVesselGuid))
                    AddOrbits(committed[i], read, orbits);
            foreach (StationMeetingCandidate c in station.Candidates)
                AddOrbits(c.StationRecording, read, orbits);
            orbits.SortCounted((a, b) => b.startUT.CompareTo(a.startUT));
            // Then the docked pair's, from the dock on: its recording may run on as the ship's own flight home.
            var docked = new List<OrbitSegment>();
            foreach (StationMeetingCandidate c in station.Candidates)
                AddOrbits(c.DockedStack, read, docked);
            docked.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            orbits.AddRange(docked);
            for (int i = 0; i < orbits.Count && i < MaxOrbitsTried; i++)
                if (Passes(orbits[i], station))
                {
                    orbit = orbits[i];
                    from = "recording";
                    return true;
                }
            for (int m = 0; m < station.Meetings.Count; m++)
            {
                StationMeetingPoint meeting = station.Meetings[m];
                double mu = bodies.GravParameter(meeting.BodyName);
                if (!meeting.HasVelocity || !(mu > 0.0) || !TwoBodyOrbit.TryCreate(
                        meeting.Inertial, meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity,
                        mu, meeting.UT, out TwoBodyOrbit through))
                    continue;
                orbit = BallisticExtrapolator.CreateSegmentStoredFrame(through, meeting.BodyName, meeting.UT, meeting.UT);
                from = "meeting";
                if (FlightGlobalsBodyInfo.TryAsPhaseAnchor(Reading(orbit), out _, out _))
                    return true;
            }
            orbit = default(OrbitSegment);
            from = "nothing";
            return false;
        }

        // A flight of this tree that a later attempt replaced; the build's tree holds only those that count, a
        // further ship's under its own ids. A ship's row repeats its recording, which is in the list too.
        private bool IsReplaced(Recording rec)
            => rec.ShipRowOf != null
                || (string.Equals(rec.TreeId, tree.Id, StringComparison.Ordinal) && !tree.TryGetNamed(rec.RecordingId, out _));

        private static void AddOrbits(Recording rec, HashSet<Recording> read, List<OrbitSegment> into)
        {
            if (rec == null || !read.Add(rec))
                return;
            // Where the recording left it, which is the orbit an untouched station is on.
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody))
                into.Add(rec.TerminalOrbitAsSegment());
            if (rec.OrbitSegments == null)
                return;
            for (int i = 0; i < rec.OrbitSegments.Count; i++)
                if (!rec.OrbitSegments[i].isPredicted && !string.IsNullOrEmpty(rec.OrbitSegments[i].bodyName))
                    into.Add(rec.OrbitSegments[i]);
        }

        private bool Passes(in OrbitSegment orbit, Station station)
        {
            StationLiveOrbit reading = Reading(orbit);
            for (int m = 0; m < station.Meetings.Count; m++)
            {
                // Which orbit was recorded there, not how far the ship could follow another one.
                StationMeetingPoint meeting = station.Meetings[m];
                meeting.Reach = null;
                if (StationOrbitMatch.Classify(meeting, null, reading).Class != StationOrbitClass.Match)
                    return false;
            }
            return true;
        }

        private string NameOf(Station station)
        {
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && !committed[i].IsDebris && !string.IsNullOrEmpty(committed[i].VesselName)
                    && MissionPeriodicity.IsSameAnchorIdentity(
                        station.Pid, station.Guid, committed[i].VesselPersistentId, committed[i].RecordedVesselGuid))
                    return committed[i].VesselName;
            return null;
        }

        // ------------------------------------------------------------------ what the build asks

        public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
        {
            Station station = Known(vesselPid, recordedGuid);
            if (station == null)
                return live.ReadStationOrbit(vesselPid, recordedGuid);
            StationLiveOrbit answer = station.Answer;
            if (answer.AsRecorded)
                answer.ReadUT = readUT;
            return answer;
        }

        public bool TryGetVesselOrbit(uint vesselPid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
        {
            Station station = Known(vesselPid, recordedVesselGuid);
            return station != null && (station.Answer.AsRecorded || station.IsShipThatLeft)
                ? FlightGlobalsBodyInfo.TryAsPhaseAnchor(station.Answer, out periodSeconds, out orbitBodyName)
                : bodies.TryGetVesselOrbit(vesselPid, recordedVesselGuid, out periodSeconds, out orbitBodyName);
        }

        public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string bodyName) => live.BodyRotationOf(bodyName);
        public StationLiveOrbit ReadBodyOrbit(string bodyName)
            => bodies is IMoonOrbitSource moons ? moons.ReadBodyOrbit(bodyName) : default(StationLiveOrbit);
        public bool TryGetOrbitLimits(string bodyName, out BodyOrbitLimits limits)
        {
            limits = default(BodyOrbitLimits);
            return bodies is IBodyOrbitLimitsSource source && source.TryGetOrbitLimits(bodyName, out limits);
        }

        // Null, as for a source that is none itself.
        Reaim.TourBody Reaim.ITourBodies.Find(string name) => (bodies as Reaim.ITourBodies)?.Find(name);
        string Reaim.ITourBodies.HomeName => (bodies as Reaim.ITourBodies)?.HomeName;

        public double RotationPeriod(string bodyName) => bodies.RotationPeriod(bodyName);
        public double OrbitPeriod(string bodyName) => bodies.OrbitPeriod(bodyName);
        public string ReferenceBodyName(string bodyName) => bodies.ReferenceBodyName(bodyName);
        public double SoiRadius(string bodyName) => bodies.SoiRadius(bodyName);
        public double OrbitalVelocity(string bodyName) => bodies.OrbitalVelocity(bodyName);
        public double GravParameter(string bodyName) => bodies.GravParameter(bodyName);
        public double Radius(string bodyName) => bodies.Radius(bodyName);
    }
}
