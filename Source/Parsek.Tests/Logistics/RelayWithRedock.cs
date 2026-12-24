using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The committed ground relay <c>rover-relay-c-recorded</c> with its stay at rover B (155.82 to
    /// 212.54) flown as two docks: C lets go at 170, stands beside B for 20 s and docks again at 190.
    /// Everything else, the run's length included, is the recording's.
    /// </summary>
    internal static class RelayWithRedock
    {
        internal const double LetGoUT = 170.0;
        internal const double RedockUT = 190.0;
        internal const string BetweenC = "between-c";
        internal const string BetweenB = "between-b";
        internal const string Redocked = "redocked";

        internal static void Apply(RecordingTree tree) => Apply(tree, bothSidesRecorded: true);

        internal static void Apply(RecordingTree tree, bool bothSidesRecorded)
        {
            Recording docked = tree.Recordings[RoverRelayCOracleTests.PickupRecordingId];
            BranchPoint undock = tree.BranchPoints.Single(b => b.Id == docked.ChildBranchPointId);
            Recording c = undock.ChildRecordingIds.Select(id => tree.Recordings[id]).Single(r => r.VesselName == "C");

            Recording again = Piece(docked, Redocked, RedockUT, docked.EndUT);
            Recording waitC = Piece(docked, BetweenC, LetGoUT, RedockUT);
            Recording waitB = Piece(docked, BetweenB, LetGoUT, RedockUT);
            waitC.VesselName = "C";
            waitC.VesselPersistentId = c.VesselPersistentId;
            waitC.RecordedVesselGuid = c.RecordedVesselGuid;
            waitC.RouteConnectionWindows = waitB.RouteConnectionWindows = null;
            Clip(docked, docked.StartUT, LetGoUT);

            var letGo = new BranchPoint { Id = "let-go", UT = LetGoUT, Type = BranchPointType.Undock };
            var redock = new BranchPoint
            {
                Id = "redock", UT = RedockUT, Type = BranchPointType.Dock, TargetVesselPersistentId = docked.VesselPersistentId
            };
            Link(docked, letGo, waitB, waitC);
            Link(waitC, redock, again);
            if (bothSidesRecorded)
                Link(waitB, redock);
            Link(again, undock);
            undock.ParentRecordingIds.Remove(docked.RecordingId);
            tree.BranchPoints.Add(letGo);
            tree.BranchPoints.Add(redock);
            foreach (Recording rec in new[] { waitB, waitC, again })
                tree.Recordings.Add(rec.RecordingId, rec);

            // The first dock moves nothing, the second what the one dock moved.
            var first = docked.RouteConnectionWindows.Single();
            var second = again.RouteConnectionWindows.Single();
            first.UndockUT = LetGoUT;
            first.UndockTransportResources = first.DockTransportResources;
            first.UndockEndpointResources = first.DockEndpointResources;
            first.UndockTransportInventory = first.DockTransportInventory;
            first.UndockEndpointInventory = first.DockEndpointInventory;
            second.WindowId = "redock-window";
            second.DockUT = RedockUT;
        }

        private static void Link(Recording parent, BranchPoint bp, params Recording[] children)
        {
            parent.ChildBranchPointId = bp.Id;
            bp.ParentRecordingIds.Add(parent.RecordingId);
            foreach (Recording child in children)
            {
                child.ParentBranchPointId = bp.Id;
                bp.ChildRecordingIds.Add(child.RecordingId);
            }
        }

        private static Recording Piece(Recording source, string id, double fromUT, double toUT)
        {
            Recording piece = Recording.DeepClone(source);
            piece.RecordingId = id;
            piece.TreeId = source.TreeId;
            Clip(piece, fromUT, toUT);
            return piece;
        }

        private static void Clip(Recording rec, double fromUT, double toUT)
        {
            rec.Points.RemoveAll(p => p.ut < fromUT || p.ut > toUT);
            var sections = new List<TrackSection>();
            foreach (TrackSection s in rec.TrackSections)
            {
                if (s.endUT <= fromUT || s.startUT >= toUT)
                    continue;
                TrackSection cut = s;
                cut.startUT = Math.Max(s.startUT, fromUT);
                cut.endUT = Math.Min(s.endUT, toUT);
                cut.frames = Between(s.frames, cut.startUT, cut.endUT);
                cut.bodyFixedFrames = Between(s.bodyFixedFrames, cut.startUT, cut.endUT);
                sections.Add(cut);
            }
            rec.TrackSections = sections;
            rec.ExplicitStartUT = fromUT;
            rec.ExplicitEndUT = toUT;
        }

        // The recorded places inside the stretch, with the nearest one either side moved to its ends:
        // the parked pair's samples lie seconds apart.
        private static List<TrajectoryPoint> Between(List<TrajectoryPoint> points, double fromUT, double toUT)
        {
            if (points == null || points.Count == 0)
                return points;
            var kept = points.Where(p => p.ut > fromUT && p.ut < toUT).ToList();
            TrajectoryPoint first = points.LastOrDefault(p => p.ut <= fromUT);
            TrajectoryPoint last = points.FirstOrDefault(p => p.ut >= toUT);
            if (first.bodyName != null) { first.ut = fromUT; kept.Insert(0, first); }
            if (last.bodyName != null) { last.ut = toUT; kept.Add(last); }
            return kept;
        }
    }
}
