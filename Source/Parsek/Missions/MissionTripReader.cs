using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads a <see cref="MissionTrip"/> from a recording tree. Every recording is given its
    /// contents: the mission's own ships, stations, or both while they are docked. The tree's root
    /// is the mission's own; a dock joins the contents of both sides; an undock divides them again
    /// by the parts of the recorded snapshots, or by vessel identity when a snapshot is missing. A
    /// vessel pid alone never tells the ship from the station: stock gives a new pid to whichever
    /// half did not keep the docked vessel's. Pure.
    /// </summary>
    internal sealed class MissionTripReader
    {
        internal const string ProblemUndockSides = "undock-sides-unknown";
        internal const string ProblemUndockNoDock = "undock-without-recorded-dock";
        internal const string ProblemDockPartner = "dock-partner-unknown";
        internal const string ProblemOwnDebrisDock = "dock-with-own-debris";
        internal const string ProblemCycle = "recordings-in-a-circle";
        internal const string ProblemSeveralStations = "starts-with-several-stations";
        internal const string ProblemTwoFlights = "vessel-recorded-twice-at-once";
        internal const string ProblemThrew = "reader-threw";

        private const double WindowEpsilonSeconds = 1e-3;

        private sealed class Contents
        {
            public bool Own;
            // Set apart by identity alone: a craft that left first may have been taken for this half.
            public bool Guessed;
            // It is a craft of another flight that a kerbal of the ship boarded. A board may name no such craft. Read by OwnShips alone.
            public bool Boarded;
            // A half of a stack no dock was recorded for: a station the flight began docked to, or its own lander. Read by OwnShips alone.
            public bool MayBeStation;
            public readonly List<MissionTripStation> Stations = new List<MissionTripStation>();

            public void Add(Contents other)
            {
                Own |= other.Own;
                Guessed |= other.Guessed;
                Boarded |= other.Boarded;
                MayBeStation |= other.MayBeStation;
                foreach (MissionTripStation s in other.Stations)
                    if (!Stations.Contains(s))
                        Stations.Add(s);
            }
        }

        private readonly RecordingTree tree;
        private readonly List<Recording> byStart = new List<Recording>();
        private readonly Dictionary<string, BranchPoint> branchPoints =
            new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
        private readonly Dictionary<string, Contents> contents =
            new Dictionary<string, Contents>(StringComparer.Ordinal);
        private readonly Dictionary<string, Contents> targets =
            new Dictionary<string, Contents>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Recording>> startedAt =
            new Dictionary<string, List<Recording>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<uint>> parts =
            new Dictionary<string, HashSet<uint>>(StringComparer.Ordinal);
        private readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<MissionTripStation> stations = new List<MissionTripStation>();
        private string problem;
        private IBodyInfo partsDocksBackBy;

        private MissionTripReader(RecordingTree tree)
        {
            this.tree = tree;
            foreach (Recording rec in tree.Recordings.Values)
                if (rec != null && !rec.IsDebris && !string.IsNullOrEmpty(rec.RecordingId))
                    byStart.Add(rec);
            byStart.Sort((a, b) =>
            {
                int cmp = a.StartUT.CompareTo(b.StartUT);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            if (tree.BranchPoints != null)
                foreach (BranchPoint bp in tree.BranchPoints)
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        branchPoints[bp.Id] = bp;
            foreach (Recording rec in byStart)
            {
                if (string.IsNullOrEmpty(rec.ParentBranchPointId))
                    continue;
                if (!startedAt.TryGetValue(rec.ParentBranchPointId, out List<Recording> list))
                    startedAt[rec.ParentBranchPointId] = list = new List<Recording>();
                list.Add(rec);
            }
        }

        /// <summary>
        /// The trip of the tree's recordings that <paramref name="memberWindows"/> (indices into
        /// <paramref name="committed"/>) draws; members of another tree are left out. Null when the
        /// tree has no drawn recording of the mission's own ships. With <paramref name="partsDocksBackBy"/> a dock back at
        /// one station after a flight to another body, or to the ground from between two stations, is a stop of its own (<see cref="TripTiming.PartsDocksBackAt"/>).
        /// </summary>
        internal static MissionTrip Read(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IBodyInfo partsDocksBackBy = null)
        {
            if (tree?.Recordings == null || memberWindows == null || committed == null)
                return null;
            var windows = new Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow>(StringComparer.Ordinal);
            foreach (var kv in memberWindows)
            {
                Recording rec = kv.Key >= 0 && kv.Key < committed.Count ? committed[kv.Key] : null;
                if (rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                    && tree.Recordings.ContainsKey(rec.RecordingId))
                    windows[rec.RecordingId] = kv.Value;
            }
            return windows.Count == 0 ? null : new MissionTripReader(tree) { partsDocksBackBy = partsDocksBackBy }.Read(windows);
        }

        /// <summary>The ships that came with the flight of <paramref name="tree"/>; null for none. Pure.</summary>
        internal static OwnShips ReadOwnShips(RecordingTree tree)
        {
            if (tree?.Recordings == null)
                return null;
            var reader = new MissionTripReader(tree);
            reader.ReadContents();
            var ships = new OwnShips();
            // The docked pair a flight began as bears the name of one of its halves, which may be the station.
            foreach (Recording rec in reader.byStart)
                if (string.IsNullOrEmpty(rec.EvaCrewName) && reader.ContentsOf(rec).MayBeStation)
                    ships.AddUnknown(rec);
            foreach (Recording rec in reader.byStart)
            {
                Contents c = reader.ContentsOf(rec);
                // A kerbal who left the ship came with it, whatever else the ship holds.
                bool kerbal = c.Own && !string.IsNullOrEmpty(rec.EvaCrewName);
                // Of a ship its kerbal boarded and brought down no real one is where they met any more.
                bool alone = !c.Guessed && (c.Boarded
                    ? c.Stations.TrueForAll(s => s.Is(rec.VesselPersistentId, rec.RecordedVesselGuid)) && reader.EndsOffItsOrbit(rec)
                    : c.Stations.Count == 0);
                if (kerbal || (c.Own && alone && !ships.IsUnknown(rec.VesselPersistentId, rec.RecordedVesselGuid)))
                    ships.Add(rec, own: true);
                else if (!c.Own)
                    ships.Add(rec, own: false);
            }
            return ships;
        }

        // Oldest first, so a station met early is known before a later recording names it.
        private void ReadContents()
        {
            foreach (Recording rec in byStart)
                ContentsOf(rec);
        }

        private MissionTrip Read(Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            ReadContents();

            Recording first = null;
            foreach (Recording rec in byStart)
                if (windows.TryGetValue(rec.RecordingId, out var w) && ContentsOf(rec).Own
                    && (first == null || w.StartUT < windows[first.RecordingId].StartUT))
                    first = rec;
            if (first == null)
                return null;

            var trip = new MissionTrip();
            double startUT = windows[first.RecordingId].StartUT;
            ReadStart(trip, first, startUT);
            ReadStops(trip, windows, startUT);
            trip.OtherVessels.AddRange(stations);
            trip.Problem = problem;
            return trip;
        }

        private void ReadStart(MissionTrip trip, Recording first, double startUT)
        {
            Contents at = ContentsOf(first);
            if (at.Stations.Count > 0)
            {
                if (at.Stations.Count > 1)
                    problem = problem ?? ProblemSeveralStations;
                SetStartStation(trip, at.Stations[0], IsGround(first));
                return;
            }
            bool fromItsStart = Math.Abs(startUT - first.StartUT) <= StationOriginLock.UndockMatchSeconds;
            BranchPoint bp = fromItsStart ? Find(first.ParentBranchPointId) : null;
            if (bp != null && bp.Type == BranchPointType.Undock)
            {
                Contents before = ParentsOf(bp);
                if (before.Own && before.Stations.Count > 0)
                {
                    // The docked stretch says where the station stood, as at a stop: a rover that is
                    // pushed off at the undock starts its own leg flying.
                    SetStartStation(trip, before.Stations[0],
                        IsGround(first) || RecordingsOf(bp.ParentRecordingIds).Exists(IsGround));
                    trip.StartUndockUT = bp.UT;
                    return;
                }
            }
            trip.Start = !fromItsStart ? MissionTripStart.Space
                : string.IsNullOrEmpty(first.StartSituation) ? MissionTripStart.Unknown
                : IsGround(first) ? MissionTripStart.Ground
                : MissionTripStart.Space;
        }

        private static void SetStartStation(MissionTrip trip, MissionTripStation station, bool onGround)
        {
            trip.Start = MissionTripStart.Station;
            trip.StartOnGround = onGround;
            trip.StartStation = station;
            trip.StartStationPid = station.Pid;
            trip.StartStationGuid = station.Guid;
        }

        private void ReadStops(
            MissionTrip trip, Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, double startUT)
        {
            var events = new List<BranchPoint>();
            foreach (BranchPoint bp in branchPoints.Values)
                if ((bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Undock)
                    && bp.UT >= startUT - WindowEpsilonSeconds)
                    events.Add(bp);
            events.Sort((a, b) =>
            {
                int cmp = a.UT.CompareTo(b.UT);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });
            foreach (BranchPoint bp in events)
            {
                if (IsBetweenOwnShips(bp))
                    trip.OwnShipJoints.Add(bp.Id);
                if (bp.Type == BranchPointType.Undock)
                {
                    ReadUndock(trip, bp);
                    continue;
                }
                foreach (MissionTripStation station in StationsMetAt(bp, windows))
                    AddDock(trip, bp, station);
            }
        }

        // Every recorded side of a dock or an undock, before it and after it, is a ship of the mission alone. A dock
        // names its partner even when that one was not recorded, so its sides are read with it.
        private bool IsBetweenOwnShips(BranchPoint bp)
        {
            List<Contents> sides = bp.Type == BranchPointType.Dock
                ? new List<Contents>(SidesOf(bp)) : RecordingsOf(bp.ParentRecordingIds).ConvertAll(ContentsOf);
            sides.AddRange(ChildrenOf(bp).ConvertAll(ContentsOf));
            return sides.Count > 0 && sides.TrueForAll(c => c.Own && c.Stations.Count == 0);
        }

        // The stop's station leaves the ship: the undock's children hold them apart.
        private void ReadUndock(MissionTrip trip, BranchPoint bp)
        {
            Contents before = ParentsOf(bp);
            if (!before.Own)
                return;
            foreach (MissionTripStation station in before.Stations)
            {
                if (StillTogether(bp, station))
                    continue;
                if (ReferenceEquals(station, trip.StartStation) && double.IsNaN(trip.StartUndockUT))
                {
                    trip.StartUndockUT = bp.UT;
                    continue;
                }
                for (int i = trip.Stops.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(trip.Stops[i].Station, station))
                    {
                        trip.Stops[i].UndockUT = bp.UT;
                        trip.Stops[i].UndockUTs.Add(bp.UT);
                        break;
                    }
            }
        }

        private bool StillTogether(BranchPoint bp, MissionTripStation station)
        {
            foreach (Recording child in ChildrenOf(bp))
            {
                Contents c = ContentsOf(child);
                if (c.Own && c.Stations.Contains(station))
                    return true;
            }
            return false;
        }

        private void AddDock(MissionTrip trip, BranchPoint bp, MissionTripStation station)
        {
            MissionTripStop last = trip.Stops.Count > 0 ? trip.Stops[trip.Stops.Count - 1] : null;
            string home = null, away = null;
            bool again = last != null && ReferenceEquals(last.Station, station);
            // Read without the bodies, a flight on its earlier timing has every dock back as part of the one before.
            bool comesBack = again && partsDocksBackBy != null
                && (FlewToAnotherBody(bp, last.UndockUT, out home, out away)
                    ? TripTiming.PartsDocksBackAt(partsDocksBackBy, home)
                    : LeftAnotherStation(trip, station) && CameDown(bp, last.UndockUT));
            if (again && !comesBack)
            {
                last.Docks++;
                if (!double.IsNaN(last.UndockUT))
                    last.Away.Add(new KeyValuePair<double, double>(last.UndockUT, bp.UT));
                last.UndockUT = double.NaN;
                return;
            }
            IdentityAt(bp, station, out uint pid, out string guid);
            Recording stack = ChildrenOf(bp).Count > 0 ? ChildrenOf(bp)[0] : null;
            trip.Stops.Add(new MissionTripStop
            {
                Station = station,
                StationPid = pid,
                StationGuid = guid,
                DockUT = bp.UT,
                OnGround = stack != null && IsGround(stack),
                ComesBack = comesBack,
                ComesBackFromAMoon = comesBack && string.Equals(partsDocksBackBy.ReferenceBodyName(away), home, StringComparison.Ordinal),
            });
        }

        // The ship that docks here round `home` was at another body since `sinceUT`, last at `away`: it comes back from a trip of
        // its own, and nothing holds the station to where it left it.
        private bool FlewToAnotherBody(BranchPoint dock, double sinceUT, out string home, out string away)
        {
            home = away = null;
            if (partsDocksBackBy == null || double.IsNaN(sinceUT))
                return false;
            foreach (Recording rec in FlownTo(dock, sinceUT))
                for (int i = (rec.OrbitSegments?.Count ?? 0) - 1; i >= 0 && rec.OrbitSegments[i].endUT > sinceUT; i--)
                    if (!string.Equals(home = home ?? rec.OrbitSegments[i].bodyName, away = rec.OrbitSegments[i].bodyName, StringComparison.Ordinal))
                        return true;
            return false;
        }

        // It was on the ground since `sinceUT`: it goes up again when the station passes over it as it did, and on the way down it
        // came from where another station had brought it.
        private bool CameDown(BranchPoint dock, double sinceUT)
        {
            foreach (Recording rec in FlownTo(dock, sinceUT))
                foreach (TrackSection at in rec.TrackSections ?? new List<TrackSection>())
                    if (at.startUT > sinceUT && (at.environment == SegmentEnvironment.SurfaceStationary || at.environment == SegmentEnvironment.SurfaceMobile))
                        return true;
            return false;
        }

        private static bool LeftAnotherStation(MissionTrip trip, MissionTripStation station)
            => (trip.StartStation != null && !ReferenceEquals(trip.StartStation, station)) || trip.Stops.Exists(s => !ReferenceEquals(s.Station, station));

        // The own ship's recordings that end at the dock, the last one first, back to `sinceUT`.
        private IEnumerable<Recording> FlownTo(BranchPoint dock, double sinceUT)
        {
            foreach (Recording parent in RecordingsOf(dock.ParentRecordingIds))
                for (Recording rec = ContentsOf(parent).Own ? parent : null; rec != null && rec.EndUT > sinceUT; rec = BeforeIt(rec))
                    yield return rec;

            Recording BeforeIt(Recording rec)
                => RecordingsOf(Find(rec.ParentBranchPointId)?.ParentRecordingIds).Find(p => p.StartUT < rec.StartUT && ContentsOf(p).Own)
                    ?? (EarlierPieceOf(rec) is Recording piece && piece.StartUT < rec.StartUT ? piece : null);
        }

        // The pid and guid the station docked with: the dock's target, else its own recording.
        private void IdentityAt(BranchPoint bp, MissionTripStation station, out uint pid, out string guid)
        {
            string targetGuid = StationMeetingDiagnostic.ResolveDockPartnerGuid(tree, bp);
            if (bp.TargetVesselPersistentId != 0 && station.Is(bp.TargetVesselPersistentId, targetGuid))
            {
                pid = bp.TargetVesselPersistentId;
                guid = targetGuid;
                return;
            }
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                if (!ContentsOf(parent).Own && ContentsOf(parent).Stations.Contains(station))
                {
                    pid = parent.VesselPersistentId;
                    guid = parent.RecordedVesselGuid;
                    return;
                }
            pid = station.Pid;
            guid = station.Guid;
        }

        // The stations an own ship drawn at the dock meets there and does not hold already. A dock
        // whose own side was not recorded counts by the docked vessel's recording.
        private List<MissionTripStation> StationsMetAt(
            BranchPoint bp, Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var met = new List<MissionTripStation>();
            List<Recording> parents = RecordingsOf(bp.ParentRecordingIds);
            List<Contents> sides = SidesOf(bp);
            bool ownParent = false;
            for (int i = 0; i < parents.Count; i++)
            {
                if (!sides[i].Own)
                    continue;
                ownParent = true;
                if (Covers(windows, parents[i], bp.UT))
                    AddOthers(met, sides, sides[i]);
            }
            if (ownParent || !ChildrenOf(bp).Exists(child => Covers(windows, child, bp.UT)))
                return met;
            foreach (Contents side in sides)
                if (side.Own)
                    AddOthers(met, sides, side);
            return met;
        }

        private static void AddOthers(List<MissionTripStation> met, List<Contents> sides, Contents ship)
        {
            foreach (Contents side in sides)
                foreach (MissionTripStation station in side.Stations)
                    if (!ship.Stations.Contains(station) && !met.Contains(station))
                        met.Add(station);
        }

        private static bool Covers(
            Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, Recording rec, double ut)
        {
            return windows.TryGetValue(rec.RecordingId, out var w)
                && ut >= w.StartUT - WindowEpsilonSeconds && ut <= w.EndUT + WindowEpsilonSeconds;
        }

        // ---- What each recording holds ------------------------------------------------------

        private Contents ContentsOf(Recording rec)
        {
            if (contents.TryGetValue(rec.RecordingId, out Contents known))
                return known;
            if (!open.Add(rec.RecordingId))
            {
                problem = problem ?? ProblemCycle;
                return new Contents();
            }
            Contents c = Derive(rec);
            open.Remove(rec.RecordingId);
            contents[rec.RecordingId] = c;
            return c;
        }

        private Contents Derive(Recording rec)
        {
            BranchPoint bp = Find(rec.ParentBranchPointId);
            if (bp != null)
            {
                switch (bp.Type)
                {
                    case BranchPointType.Dock:
                    case BranchPointType.Board:
                        var joined = new Contents { Boarded = bp.Type == BranchPointType.Board && IsNewToTheFlight(rec) };
                        foreach (Contents side in SidesOf(bp))
                            joined.Add(side);
                        return joined;
                    case BranchPointType.Undock:
                    case BranchPointType.JointBreak:
                    case BranchPointType.Breakup:
                    case BranchPointType.EVA:
                        return Divide(bp, rec);
                }
                // A launch or a switch to another vessel starts its recording without a tie of
                // parts: the vessel is told by who it is, first of all by the recording it goes on.
                foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                    if (IsSameVessel(rec, parent))
                        return ContentsOf(parent);
            }
            Recording before = EarlierPieceOf(rec);
            if (before != null)
                return ContentsOf(before);
            if (string.Equals(rec.RecordingId, tree.RootRecordingId, StringComparison.Ordinal)
                || (byStart.Count > 0 && string.IsNullOrEmpty(tree.RootRecordingId) && ReferenceEquals(rec, byStart[0])))
                return new Contents { Own = true };
            return HoldsStation(rec.VesselPersistentId, rec.RecordedVesselGuid);
        }

        // No recording of the tree names the vessel before this one: a craft the ship's kerbal boarded was another flight's.
        private bool IsNewToTheFlight(Recording rec)
            => !byStart.Exists(other => !ReferenceEquals(other, rec) && other.StartUT < rec.StartUT && IsSameVessel(rec, other));

        // The last the tree has of the vessel is that it came down, was recovered or was lost.
        private bool EndsOffItsOrbit(Recording rec)
        {
            TerminalState? end = byStart.FindLast(other => !other.IsDebris && IsSameVessel(rec, other))?.TerminalStateValue;
            return end == TerminalState.Landed || end == TerminalState.Splashed || end == TerminalState.Recovered || end == TerminalState.Destroyed;
        }

        // The recording this one goes on from without a branch point: the piece before it in its
        // chain, else the latest earlier recording of the same vessel.
        private Recording EarlierPieceOf(Recording rec)
        {
            if (!string.IsNullOrEmpty(rec.ChainId) && rec.ChainIndex > 0)
                foreach (Recording other in byStart)
                    if (string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                        && other.ChainBranch == rec.ChainBranch && other.ChainIndex == rec.ChainIndex - 1
                        && !ReferenceEquals(other, rec))
                        return other;
            return LatestOf(rec.VesselPersistentId, rec.RecordedVesselGuid, rec.StartUT, rec);
        }

        // The latest recording of a vessel that starts before a time. Two of them that ran at the
        // same time are a flight and the Re-Fly that replaced it: when they hold different things
        // the reader cannot tell which one counts.
        private Recording LatestOf(uint pid, string guid, double beforeUT, Recording not)
        {
            var same = new List<Recording>();
            foreach (Recording rec in byStart)
                if (rec.StartUT < beforeUT && !ReferenceEquals(rec, not)
                    && MissionPeriodicity.IsSameAnchorIdentity(pid, guid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    same.Add(rec);
            if (same.Count == 0)
                return null;
            Recording latest = same[same.Count - 1];
            foreach (Recording rec in same)
                if (!ReferenceEquals(rec, latest)
                    && rec.EndUT > latest.StartUT + WindowEpsilonSeconds && !SameContents(ContentsOf(rec), ContentsOf(latest)))
                    problem = problem ?? ProblemTwoFlights;
            return latest;
        }

        private static bool SameContents(Contents a, Contents b)
        {
            return a.Own == b.Own && a.Stations.Count == b.Stations.Count && a.Stations.TrueForAll(b.Stations.Contains);
        }

        private Contents Divide(BranchPoint bp, Recording rec)
        {
            Contents before = ParentsOf(bp);
            // A half that was only guessed to be the ship or the station alone comes apart again:
            // the guess may have been the wrong way round.
            if (before.Guessed && !(before.Own && before.Stations.Count > 0) && bp.Type == BranchPointType.Undock)
                problem = problem ?? ProblemUndockSides;
            if (!before.Own)
                return before;
            if (before.Stations.Count == 0)
            {
                // Unless the flight began on the ground, an undock of a stack no dock was recorded
                // for may leave a station the flight started docked to, or the mission's own lander.
                if (bp.Type == BranchPointType.Undock && !RootStartsOnGround())
                {
                    problem = problem ?? ProblemUndockNoDock;
                    return new Contents { Own = true, Guessed = true, Boarded = before.Boarded, MayBeStation = true };
                }
                return before;
            }
            if (bp.Type == BranchPointType.Undock)
                return DivideByParts(bp, rec, before) ?? DivideByIdentity(bp, rec, before);

            // A break or a kerbal going out leaves the two halves docked.
            var c = new Contents { Own = true };
            foreach (MissionTripStation s in before.Stations)
                if (s.Is(rec.VesselPersistentId, rec.RecordedVesselGuid))
                    c.Stations.Add(s);
            return c.Stations.Count == 0 && IsParentVessel(bp, rec) ? before : c;
        }

        // An undock's child by its parts, null when a snapshot is missing. The ship's parts are
        // those its recordings had while it flew alone; every other part of the stack is the
        // station's.
        private Contents DivideByParts(BranchPoint bp, Recording rec, Contents before)
        {
            if (before.Stations.Count != 1)
                return null;
            var ship = new HashSet<uint>();
            foreach (Recording other in byStart)
                if (other.StartUT < bp.UT && contents.TryGetValue(other.RecordingId, out Contents held)
                    && held.Own && held.Stations.Count == 0)
                    ship.UnionWith(PartsOf(other));
            var stack = new HashSet<uint>();
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                stack.UnionWith(PartsOf(parent));
            stack.ExceptWith(ship);
            if (ship.Count == 0 || stack.Count == 0)
                return null;

            // The child with most of the station's parts is the station; a craft that leaves it is
            // another vessel.
            Recording holder = null;
            int most = 0;
            foreach (Recording child in ChildrenOf(bp))
            {
                HashSet<uint> childParts = PartsOf(child);
                if (childParts.Count == 0)
                    return null;
                int held = 0;
                foreach (uint pid in childParts)
                    if (stack.Contains(pid))
                        held++;
                if (held > most)
                {
                    most = held;
                    holder = child;
                }
            }
            if (holder == null)
                return null;

            HashSet<uint> mine = PartsOf(rec);
            var c = new Contents { Own = mine.Overlaps(ship), Guessed = before.Guessed, MayBeStation = before.MayBeStation };
            // A Re-Fly of a half is the same vessel as the half.
            if (ReferenceEquals(rec, holder) || IsSameVessel(rec, holder))
            {
                if (!c.Own)
                    before.Stations[0].AddIdentity(rec.VesselPersistentId, rec.RecordedVesselGuid);
                c.Stations.Add(before.Stations[0]);
            }
            else if (!c.Own)
                c.Add(HoldsStation(rec.VesselPersistentId, rec.RecordedVesselGuid));
            return c;
        }

        // An undock's child by who it is. A child with the station's identity is the station, else
        // the one that flew as the ship before the dock is the ship and the other half, the station,
        // got a new identity.
        private Contents DivideByIdentity(BranchPoint bp, Recording rec, Contents before)
        {
            if (before.Stations.Count == 1)
            {
                MissionTripStation station = before.Stations[0];
                List<Recording> children = ChildrenOf(bp);
                bool stationKeptIt = children.Exists(ch => station.Is(ch.VesselPersistentId, ch.RecordedVesselGuid));
                Predicate<Recording> isShip = stationKeptIt
                    ? (Predicate<Recording>)(ch => !station.Is(ch.VesselPersistentId, ch.RecordedVesselGuid))
                    : ch => IsShipBeforeDock(bp, ch);
                // The half with a new identity must be one vessel, and both halves must be there.
                List<Recording> others = children.FindAll(stationKeptIt ? isShip : ch => !isShip(ch));
                bool isStation = !isShip(rec);
                if (others.Count == children.Count)
                    others.Clear();
                if (others.Count > 0 && others.TrueForAll(o => IsSameVessel(o, others[0])))
                {
                    var c = new Contents { Own = !isStation, Guessed = true, MayBeStation = before.MayBeStation };
                    if (isStation)
                    {
                        station.AddIdentity(rec.VesselPersistentId, rec.RecordedVesselGuid);
                        c.Stations.Add(station);
                    }
                    return c;
                }
            }
            problem = problem ?? ProblemUndockSides;
            return new Contents { Own = true, Guessed = true, MayBeStation = before.MayBeStation };
        }

        private HashSet<uint> PartsOf(Recording rec)
        {
            if (!parts.TryGetValue(rec.RecordingId, out HashSet<uint> known))
                parts[rec.RecordingId] = known = VesselIdentity.PartPids(rec);
            return known;
        }

        // True when the recording's vessel is an own ship that flew before this undock.
        private bool IsShipBeforeDock(BranchPoint undock, Recording rec)
        {
            foreach (Recording other in byStart)
                if (other.StartUT < undock.UT && !ReferenceEquals(other, rec)
                    && contents.TryGetValue(other.RecordingId, out Contents c) && c.Own && c.Stations.Count == 0
                    && IsSameVessel(rec, other))
                    return true;
            return false;
        }

        private bool IsParentVessel(BranchPoint bp, Recording rec)
        {
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                if (IsSameVessel(rec, parent))
                    return true;
            return false;
        }

        private static bool IsSameVessel(Recording a, Recording b)
        {
            return MissionPeriodicity.IsSameAnchorIdentity(
                a.VesselPersistentId, a.RecordedVesselGuid, b.VesselPersistentId, b.RecordedVesselGuid);
        }

        private Contents ParentsOf(BranchPoint bp)
        {
            var c = new Contents();
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                c.Add(ContentsOf(parent));
            return c;
        }

        // The vessels a dock joins: its recorded parents and, with one parent, the vessel it names.
        private List<Contents> SidesOf(BranchPoint bp)
        {
            var sides = new List<Contents>();
            List<Recording> parents = RecordingsOf(bp.ParentRecordingIds);
            foreach (Recording parent in parents)
                sides.Add(ContentsOf(parent));
            if (parents.Count == 1)
                sides.Add(TargetOf(bp, parents[0]));
            return sides;
        }

        private Contents TargetOf(BranchPoint bp, Recording parent)
        {
            if (targets.TryGetValue(bp.Id, out Contents known))
                return known;
            Contents c = ReadTarget(bp, parent);
            targets[bp.Id] = c;
            return c;
        }

        private Contents ReadTarget(BranchPoint bp, Recording parent)
        {
            uint pid = bp.TargetVesselPersistentId;
            string guid = pid != 0 ? StationMeetingDiagnostic.ResolveDockPartnerGuid(tree, bp) : null;
            if (pid == 0 || MissionPeriodicity.IsSameAnchorIdentity(
                    pid, guid, parent.VesselPersistentId, parent.RecordedVesselGuid))
            {
                if (bp.Type == BranchPointType.Dock)
                    problem = problem ?? ProblemDockPartner;
                return new Contents();
            }
            Recording latest = LatestOf(pid, guid, bp.UT - WindowEpsilonSeconds, parent);
            if (latest != null)
            {
                Contents at = ContentsOf(latest);
                if (!at.Own || at.Stations.Count == 0)
                    return at;
                // Last recorded docked to the mission's ship: the station by itself.
                MissionTripStation alone = at.Stations.Find(s => s.Is(pid, guid));
                if (alone == null)
                    return at;
                var c = new Contents();
                c.Stations.Add(alone);
                return c;
            }
            if (StationMeetingDiagnostic.IsOwnDebrisTarget(tree, bp, guid))
            {
                problem = problem ?? ProblemOwnDebrisDock;
                return new Contents { Own = true };
            }
            return HoldsStation(pid, guid);
        }

        private Contents HoldsStation(uint pid, string guid)
        {
            var c = new Contents();
            MissionTripStation station = stations.Find(s => s.Is(pid, guid));
            if (station == null)
                stations.Add(station = new MissionTripStation(pid, guid));
            c.Stations.Add(station);
            return c;
        }

        private bool RootStartsOnGround()
        {
            Recording root = !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording r) ? r
                : byStart.Count > 0 ? byStart[0] : null;
            return root != null && IsGround(root);
        }

        private static bool IsGround(Recording rec)
        {
            return rec.StartSituation == "Prelaunch" || rec.StartSituation == "Landed"
                || rec.StartSituation == "Splashed";
        }

        private BranchPoint Find(string id)
        {
            return !string.IsNullOrEmpty(id) && branchPoints.TryGetValue(id, out BranchPoint bp) ? bp : null;
        }

        // A Re-Fly's recording names the branch point but is not in the branch point's list.
        private List<Recording> ChildrenOf(BranchPoint bp)
        {
            List<Recording> children = RecordingsOf(bp.ChildRecordingIds);
            if (startedAt.TryGetValue(bp.Id, out List<Recording> started))
                foreach (Recording rec in started)
                    if (!children.Contains(rec))
                        children.Add(rec);
            return children;
        }

        private List<Recording> RecordingsOf(List<string> ids)
        {
            var result = new List<Recording>();
            if (ids != null)
                foreach (string id in ids)
                    if (!string.IsNullOrEmpty(id) && tree.Recordings.TryGetValue(id, out Recording rec)
                        && rec != null && !rec.IsDebris)
                        result.Add(rec);
            return result;
        }
    }
}
