using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The port of the station a recorded ship undocked from (<see cref="StationDockPort"/>). Pure over the tree.</summary>
    internal static class StationLeavePort
    {
        /// <summary>
        /// Null when <paramref name="shipId"/>, with the pieces of its chain before it, did not begin at an undock
        /// from <paramref name="station"/>, or the recording has no place beside it. The place of the port is read from
        /// the station's own snapshot, taken right after the undock: the flight may have turned it while docked.
        /// Where the ship stood docked is read from the first piece, whichever piece is asked for: a later one can begin
        /// hundreds of metres out (the split rules cut at an engine burn beside the station).
        /// </summary>
        internal static StationDockPort Find(RecordingTree tree, string shipId, Recording station)
        {
            Recording ship = First(tree, shipId);
            BranchPoint undock = string.IsNullOrEmpty(ship?.ParentBranchPointId) || tree.BranchPoints == null
                ? null : tree.BranchPoints.Find(b => b != null && b.Id == ship.ParentBranchPointId);
            Recording left = First(tree, station?.RecordingId);
            if (undock == null || undock.Type != BranchPointType.Undock || undock.ParentRecordingIds == null
                || undock.ParentRecordingIds.Count == 0 || SnapshotAtStart(left) == null
                || left.ParentBranchPointId != undock.Id
                || !tree.Recordings.TryGetValue(undock.ParentRecordingIds[0] ?? "", out Recording pair) || pair == null
                || !TryFirstOffset(StationLeaveInversion.Derive(tree, ship, out _)?.Sections ?? ship.TrackSections,
                    left.RecordingId, station.RecordingId, undock.UT, out Vector3d docked))
                return null;
            return new StationDockPort(
                SnapshotAtStart(pair), UndockStationHalf.PartsOf(ship), SnapshotAtStart(left), docked) { LeftUT = undock.UT };
        }

        /// <summary>The vessel as its recording began: the ghost's snapshot, or the vessel's own where the two are one.</summary>
        internal static ConfigNode SnapshotAtStart(Recording rec) => rec?.GhostVisualSnapshot ?? rec?.VesselSnapshot;

        // The first piece of the chain a recording was cut into.
        private static Recording First(RecordingTree tree, string id)
        {
            if (tree?.Recordings == null || string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording rec))
                return null;
            if (rec == null || string.IsNullOrEmpty(rec.ChainId))
                return rec;
            foreach (Recording other in tree.Recordings.Values)
                if (other != null && other.ChainId == rec.ChainId && other.ChainBranch == rec.ChainBranch
                    && other.ChainIndex < rec.ChainIndex)
                    rec = other;
            return rec;
        }

        // How long after the undock its first place beside the station may be to count as the docked one.
        private const double FirstSampleSeconds = 5.0;

        // Where the ship stood when it let go: its first place beside the station, right after the undock.
        private static bool TryFirstOffset(
            IReadOnlyList<TrackSection> beside, string stationId, string laterStationId, double undockUT, out Vector3d offset)
        {
            offset = Vector3d.zero;
            for (int i = 0; beside != null && i < beside.Count; i++)
            {
                TrackSection section = beside[i];
                if (section.referenceFrame != ReferenceFrame.Relative || section.frames == null || section.frames.Count == 0
                    || (section.anchorRecordingId != stationId && section.anchorRecordingId != laterStationId))
                    continue;
                TrajectoryPoint first = section.frames[0];
                if (first.ut > undockUT + FirstSampleSeconds)
                    return false;
                offset = new Vector3d(first.latitude, first.longitude, first.altitude);
                return true;
            }
            return false;
        }
    }
}
