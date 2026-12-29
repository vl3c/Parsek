using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // A ship that left a station and is cut into two recordings while still beside it, with the station's port turned
    // since (todo TURNED-PORT-VISITS). It needs the real commit pass, so it lives here.
    public partial class SplitRuleV4JudgmentTests
    {
        private static void Beside(Recording ship, int section, string station, double from, double to)
        {
            TrackSection s = ship.TrackSections[section];
            s.referenceFrame = ReferenceFrame.Relative;
            s.anchorRecordingId = station;
            s.bodyFixedFrames = s.frames;
            s.frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
                s.frames.Add(new TrajectoryPoint
                {
                    ut = s.startUT + (s.endUT - s.startUT) * i / 10, latitude = from + (to - from) * i / 10,
                    bodyName = "Kerbin", rotation = new Quaternion(0, 0, 0, 1),
                });
            ship.TrackSections[section] = s;
        }

        private static ConfigNode Hull(double ut, params (uint pid, int parent, float x)[] parts)
        {
            ConfigNode vessel = OrbitSnapshot(ut, 680000, 0.006);
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("persistentId", p.pid.ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", p.parent.ToString(CultureInfo.InvariantCulture));
                part.AddValue("position", p.x.ToString("R", CultureInfo.InvariantCulture) + ",0,0");
                part.AddValue("rotation", "0,0,0,1");
            }
            return vessel;
        }

        // catches: the later piece taking its own first place, 213 m out, for the docked one, so that the ship jumped 300 m
        // onto the turned port's side at the cut.
        [Fact]
        public void AShipCutBesideTheStationItLeft_KeepsItsPlaceByTheTurnedPort()
        {
            Recording pair = Build("pair", -1000, Lko(1000));
            pair.VesselPersistentId = 1;
            pair.ChildBranchPointId = "u";
            Recording tug = Build("tug", 0, Coast(80), Lko(1900), Coast(46), Burn(30), Falling(1000));
            tug.ParentBranchPointId = "u";
            tug.VesselPersistentId = 2;
            Recording left = Build("st", 0, Lko(3056));
            left.ParentBranchPointId = "u";
            left.VesselPersistentId = 1;
            Beside(tug, 0, "st", 3, 130);
            Beside(tug, 2, "st", 327, 213);
            Beside(tug, 3, "st", 213, 600);
            pair.GhostVisualSnapshot = Hull(-1000, (1, 0, 0), (2, 0, 2), (10, 1, 3));
            left.GhostVisualSnapshot = Hull(0.1, (1, 0, 0), (2, 0, 2));
            tug.GhostVisualSnapshot = Hull(0.1, (10, 0, 0));
            var tree = new RecordingTree { Id = "tz", TreeName = "tz", RootRecordingId = "pair" };
            foreach (Recording r in new[] { pair, tug, left })
                tree.AddOrReplaceRecording(r);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "u", UT = 0, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "pair" }, ChildRecordingIds = new List<string> { "tug", "st" },
            });
            CommitAtVersion4(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored("tz");
            output.WriteLine(RowSummary(stored));
            Recording station = stored.Recordings["st"];
            List<Recording> pieces = stored.Recordings.Values.Where(r => r.VesselPersistentId == 2).OrderBy(r => r.StartUT).ToList();
            Assert.Equal(2, pieces.Count(r => r.TrackSections.Any(s => s.referenceFrame == ReferenceFrame.Relative)));

            double dockedWeight = double.NaN;
            double cutBefore = double.NaN;
            foreach (Recording piece in pieces.Where(r => r.TrackSections.Any(s => s.referenceFrame == ReferenceFrame.Relative)))
            {
                StationDockPort port = StationLeavePort.Find(stored, piece.RecordingId, station);
                Assert.NotNull(port);
                Assert.Equal(2u, port.PartPid);
                Assert.Equal(0.0, port.LeftUT);
                Assert.True(port.TryRecordedPose(1u, out Vector3 recorded, out _));
                List<TrackSection> beside = piece.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Relative).ToList();
                double first = port.WeightAt(new Vector3d(beside[0].frames[0].latitude, 0, 0), recorded);
                if (double.IsNaN(dockedWeight))
                    dockedWeight = first;
                else
                    Assert.Equal(cutBefore, first);
                TrajectoryPoint last = beside[beside.Count - 1].frames.Last();
                cutBefore = port.WeightAt(new Vector3d(last.latitude, 0, 0), recorded);
            }
            Assert.Equal(1.0, dockedWeight);
            Assert.Equal(0.0, cutBefore);
        }
    }
}
