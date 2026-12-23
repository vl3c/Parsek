using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads a <see cref="MissionTrip"/> from a recording tree. Every recording is given its
    /// contents: the mission's own ships, stations, or both while they are docked. The tree's root
    /// is the mission's own; a dock joins the contents of both sides; an undock divides them again
    /// by vessel identity. A pid alone never tells the ship from the station: stock gives a new pid
    /// to whichever half did not keep the docked vessel's. Pure.
    /// </summary>
    internal sealed class MissionTripReader
    {
        internal const string ProblemUndockSides = "undock-sides-unknown";
        internal const string ProblemUndockNoDock = "undock-without-recorded-dock";
        internal const string ProblemDockPartner = "dock-partner-unknown";
        internal const string ProblemOwnDebrisDock = "dock-with-own-debris";
        internal const string ProblemCycle = "recordings-in-a-circle";

        private const double WindowEpsilonSeconds = 1e-3;

        private sealed class Contents
        {
            public bool Own;
            public readonly List<MissionTripStation> Stations = new List<MissionTripStation>();

            public void Add(Contents other)
            {
                Own |= other.Own;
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
        private readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<MissionTripStation> stations = new List<MissionTripStation>();
        private string problem;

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
        }

        /// <summary>
        /// The trip of the tree's recordings that <paramref name="memberWindows"/> (indices into
        /// <paramref name="committed"/>) draws; members of another tree are left out. Null when the
        /// tree has no drawn recording of the mission's own ships.
        /// </summary>
        internal static MissionTrip Read(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed)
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
            return windows.Count == 0 ? null : new MissionTripReader(tree).Read(windows);
        }

        private MissionTrip Read(Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            // Oldest first, so a station met early is known before a later recording names it.
            foreach (Recording rec in byStart)
                ContentsOf(rec);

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
            trip.Problem = problem;
            return trip;
        }

        private void ReadStart(MissionTrip trip, Recording first, double startUT)
        {
            Contents at = ContentsOf(first);
            if (at.Stations.Count > 0)
            {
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
                    SetStartStation(trip, before.Stations[0], IsGround(first));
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
                if (bp.Type == BranchPointType.Undock)
                {
                    ReadUndock(trip, bp);
                    continue;
                }
                if (!IsDrawn(bp, windows))
                    continue;
                List<Contents> sides = SidesOf(bp);
                if (!sides.Exists(s => s.Own))
                    continue;
                foreach (Contents side in sides)
                    if (!side.Own)
                        foreach (MissionTripStation station in side.Stations)
                            AddDock(trip, bp, station);
            }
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
            if (last != null && ReferenceEquals(last.Station, station))
            {
                last.Docks++;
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
            });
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

        // A dock is part of the trip when an own ship's recording that flew into it is drawn there;
        // a dock whose own side was not recorded counts by the docked vessel's.
        private bool IsDrawn(BranchPoint bp, Dictionary<string, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            bool ownParent = false;
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
            {
                if (!ContentsOf(parent).Own)
                    continue;
                ownParent = true;
                if (Covers(windows, parent, bp.UT))
                    return true;
            }
            if (ownParent)
                return false;
            foreach (Recording child in ChildrenOf(bp))
                if (Covers(windows, child, bp.UT))
                    return true;
            return false;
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
                        var joined = new Contents();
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
                // parts: the vessel is told by who it is.
            }
            Recording before = EarlierPieceOf(rec);
            if (before != null)
                return ContentsOf(before);
            if (string.Equals(rec.RecordingId, tree.RootRecordingId, StringComparison.Ordinal)
                || (byStart.Count > 0 && string.IsNullOrEmpty(tree.RootRecordingId) && ReferenceEquals(rec, byStart[0])))
                return new Contents { Own = true };
            return HoldsStation(rec.VesselPersistentId, rec.RecordedVesselGuid);
        }

        // The recording this one goes on from without a branch point: the piece before it in its
        // chain, else the latest earlier recording of the same vessel.
        private Recording EarlierPieceOf(Recording rec)
        {
            Recording best = null;
            foreach (Recording other in byStart)
            {
                if (!(other.StartUT < rec.StartUT) || ReferenceEquals(other, rec))
                    continue;
                if (!string.IsNullOrEmpty(rec.ChainId) && rec.ChainIndex > 0
                    && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                    && other.ChainBranch == rec.ChainBranch && other.ChainIndex == rec.ChainIndex - 1)
                    return other;
                if (MissionPeriodicity.IsSameAnchorIdentity(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, other.VesselPersistentId, other.RecordedVesselGuid))
                    best = other;
            }
            return best;
        }

        private Contents Divide(BranchPoint bp, Recording rec)
        {
            Contents before = ParentsOf(bp);
            if (!before.Own)
                return before;
            if (before.Stations.Count == 0)
            {
                // In space an undock of a stack no dock was recorded for may leave a station the
                // flight started docked to, or the mission's own lander.
                if (bp.Type == BranchPointType.Undock && RootStartsInSpace())
                    problem = problem ?? ProblemUndockNoDock;
                return before;
            }

            // The children that carry a station's identity hold that station.
            var c = new Contents();
            var elsewhere = new List<MissionTripStation>();
            bool stationChild = false;
            foreach (Recording child in ChildrenOf(bp))
                foreach (MissionTripStation s in before.Stations)
                    if (s.Is(child.VesselPersistentId, child.RecordedVesselGuid))
                    {
                        stationChild = true;
                        elsewhere.Add(s);
                        if (ReferenceEquals(child, rec))
                            c.Stations.Add(s);
                    }
            if (c.Stations.Count > 0)
            {
                // A break or a kerbal going out leaves the two halves docked.
                if (bp.Type != BranchPointType.Undock)
                    c.Own = true;
                return c;
            }
            if (bp.Type != BranchPointType.Undock)
                return IsParentVessel(bp, rec) ? before : new Contents { Own = true };
            if (stationChild)
            {
                c.Own = true;
                foreach (MissionTripStation s in before.Stations)
                    if (!elsewhere.Contains(s))
                        c.Stations.Add(s);
                return c;
            }

            // No child has the station's identity: the docked vessel kept the ship's, and the other
            // half, the station, got a new one.
            if (before.Stations.Count == 1 && ChildrenOf(bp).Count == 2)
            {
                Recording other = ChildrenOf(bp)[ReferenceEquals(ChildrenOf(bp)[0], rec) ? 1 : 0];
                bool recIsShip = IsShipBeforeDock(bp, rec), otherIsShip = IsShipBeforeDock(bp, other);
                if (recIsShip != otherIsShip)
                {
                    if (recIsShip)
                        return new Contents { Own = true };
                    before.Stations[0].AddIdentity(rec.VesselPersistentId, rec.RecordedVesselGuid);
                    c.Stations.Add(before.Stations[0]);
                    return c;
                }
            }
            problem = problem ?? ProblemUndockSides;
            return new Contents { Own = true };
        }

        // True when the recording's vessel is an own ship that flew before this undock.
        private bool IsShipBeforeDock(BranchPoint undock, Recording rec)
        {
            foreach (Recording other in byStart)
                if (other.StartUT < undock.UT && !ReferenceEquals(other, rec)
                    && contents.TryGetValue(other.RecordingId, out Contents c) && c.Own && c.Stations.Count == 0
                    && MissionPeriodicity.IsSameAnchorIdentity(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, other.VesselPersistentId, other.RecordedVesselGuid))
                    return true;
            return false;
        }

        private bool IsParentVessel(BranchPoint bp, Recording rec)
        {
            foreach (Recording parent in RecordingsOf(bp.ParentRecordingIds))
                if (MissionPeriodicity.IsSameAnchorIdentity(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, parent.VesselPersistentId, parent.RecordedVesselGuid))
                    return true;
            return false;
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
            Recording latest = null;
            foreach (Recording rec in byStart)
                if (rec.StartUT < bp.UT - WindowEpsilonSeconds && !ReferenceEquals(rec, parent)
                    && MissionPeriodicity.IsSameAnchorIdentity(pid, guid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    latest = rec;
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

        private bool RootStartsInSpace()
        {
            Recording root = !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording r) ? r
                : byStart.Count > 0 ? byStart[0] : null;
            return root != null && !string.IsNullOrEmpty(root.StartSituation) && !IsGround(root);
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

        private List<Recording> ChildrenOf(BranchPoint bp) => RecordingsOf(bp.ChildRecordingIds);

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
