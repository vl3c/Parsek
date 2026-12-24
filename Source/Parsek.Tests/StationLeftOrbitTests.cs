using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;
using Window = Parsek.GhostPlaybackLogic.LoopUnit.MemberWindow;

namespace Parsek.Tests
{
    // A station counts as moved against the orbit on which the flight's recordings leave it
    // (route-and-loop-rules.md, "When a station counts as moved"; StationLeftOrbit).
    [Collection("Sequential")]
    public class StationLeftOrbitTests : IDisposable
    {
        private const uint Station = 7u, Ship = 8u;
        private const double Dock = 1000.0, Undock = 1500.0, End = 3000.0;
        private static readonly BodyRotation Kerbin = StationMeetingPointTests.Kerbin;

        public StationLeftOrbitTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private static string Num(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ a small flight

        private static TwoBodyOrbit Orbit(double altitude, double ut, double push = 0.0)
        {
            double r = Kerbin.Radius + altitude, v = Math.Sqrt(Kerbin.GravParameter / r);
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(r, 0, 0), new Vector3d(0, v + push, 0), Kerbin.GravParameter, ut, out TwoBodyOrbit o));
            return o;
        }

        // The orbit pushed along its way at ut.
        private static TwoBodyOrbit Pushed(in TwoBodyOrbit orbit, double ut, double push)
        {
            orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            Assert.True(TwoBodyOrbit.TryCreate(p, v + push * v.normalized, Kerbin.GravParameter, ut, out TwoBodyOrbit o));
            return o;
        }

        private static OrbitSegment Segment(in TwoBodyOrbit orbit, double from, double to)
            => BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Kerbin", from, to);

        private static Recording Piece(string id, uint pid, in TwoBodyOrbit orbit, double from, double to) => new Recording
        {
            RecordingId = id, TreeId = "t", VesselPersistentId = pid, ExplicitStartUT = from, ExplicitEndUT = to,
            OrbitSegments = new List<OrbitSegment> { Segment(orbit, from, to) },
        };

        // The ship docks, the docked pair burns by so much at 1200, and they part at 1500. The station gets a piece of
        // its own from there.
        private static RecordingTree Tree(double pairPush, bool stationPiece, out TwoBodyOrbit before, out TwoBodyOrbit after)
        {
            before = Orbit(100000.0, Dock);
            after = Pushed(before, 1200.0, pairPush);
            var tree = new RecordingTree { Id = "t", RootRecordingId = "ship" };
            Recording pair = Piece("pair", Ship, before, Dock, 1200.0);
            pair.ExplicitEndUT = Undock;
            pair.OrbitSegments.Add(Segment(after, 1200.0, Undock));
            tree.Recordings["ship"] = Piece("ship", Ship, before, 0.0, Dock);
            tree.Recordings["pair"] = pair;
            tree.Recordings["home"] = Piece("home", Ship, after, Undock, End);
            if (stationPiece)
                tree.Recordings["station"] = Piece("station", Station, after, Undock, End);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dock", Type = BranchPointType.Dock, UT = Dock, TargetVesselPersistentId = Station,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "pair" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undock", Type = BranchPointType.Undock, UT = Undock, ParentRecordingIds = new List<string> { "pair" },
                ChildRecordingIds = stationPiece ? new List<string> { "home", "station" } : new List<string> { "home" },
            });
            return tree;
        }

        private static StationMeetingPoint Meeting(RecordingTree tree, in TwoBodyOrbit before, double windowEnd)
        {
            before.GetStateAtUT(Dock, out Vector3d p, out Vector3d v);
            var meeting = new StationMeetingPoint
            {
                Source = StationMeetingSource.DockBranchPoint, BodyName = "Kerbin", UT = Dock, Inertial = p,
                HasVelocity = true, InertialVelocity = v,
            };
            var candidate = new StationMeetingCandidate { StationPid = Station, UT = Dock, BranchPointId = "dock" };
            StationLeftOrbit.AddTo(ref meeting, candidate, tree,
                new Dictionary<int, Window> { [0] = new Window(0.0, windowEnd) }, StationMeetingPointTests.Bodies);
            return meeting;
        }

        private static StationOrbitMatchResult Judge(in StationMeetingPoint meeting, in TwoBodyOrbit now, double ut)
            => StationOrbitMatch.Classify(meeting, null, new StationLiveOrbit
            {
                Found = true, Elements = Segment(now, ut, ut + 1.0), BodyRadius = Kerbin.Radius,
                BodyGravParameter = Kerbin.GravParameter, BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
            });

        [Theory]
        [InlineData(5.0, true)]
        [InlineData(60.0, true)]
        [InlineData(5.0, false)] // no piece of its own after the recorded undock: the last orbit of the docked pair
        [InlineData(60.0, false)]
        public void AStationTheFlightItselfPushed_IsInPlace(double push, bool stationPiece)
        {
            RecordingTree tree = Tree(push, stationPiece, out TwoBodyOrbit before, out TwoBodyOrbit after);
            StationMeetingPoint meeting = Meeting(tree, before, End);
            Assert.True(meeting.HasLeft);
            Assert.Equal(stationPiece, meeting.LeftAlone);

            StationOrbitMatchResult untouched = Judge(meeting, after, 9000.0);
            Assert.Equal(StationOrbitClass.Match, untouched.Class);
            Assert.True(untouched.AsLeft);
            Assert.InRange(untouched.LeftMissMeters, 0.0, 1.0);

            // Without what the recordings say it reads moved.
            meeting.HasLeft = false;
            Assert.Equal(StationOrbitClass.Moved, Judge(meeting, after, 9000.0).Class);
        }

        // A station with no command part: no undock is recorded, and the pair's recording is the ship's flight home.
        [Fact]
        public void AnUndockThatIsNotRecorded_SaysNothingAboutTheStation()
        {
            RecordingTree tree = Tree(0.0, false, out TwoBodyOrbit before, out _);
            tree.BranchPoints.RemoveAll(b => b.Type == BranchPointType.Undock);
            tree.Recordings.Remove("home");
            tree.Recordings["pair"] = Piece("pair", Ship, Pushed(before, Undock, 300.0), Dock, End);
            StationMeetingPoint meeting = Meeting(tree, before, End);
            Assert.False(meeting.HasLeft);
            Assert.Equal(StationOrbitClass.Match, Judge(meeting, before, 9000.0).Class);
        }

        // A kerbal goes out and comes back while the two are docked: the pair goes on in other pieces.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AWalkOutsideWhileDocked_KeepsThePair(bool stationPiece)
        {
            RecordingTree tree = Tree(5.0, stationPiece, out TwoBodyOrbit before, out TwoBodyOrbit after);
            tree.Recordings["pair"] = Piece("pair", Ship, before, Dock, 1100.0);
            tree.Recordings["kerbal"] = Piece("kerbal", 9u, before, 1100.0, 1150.0);
            tree.Recordings["kerbal"].EvaCrewName = "Jebediah Kerman";
            tree.Recordings["out"] = Piece("out", Ship, before, 1100.0, 1150.0);
            Recording back = Piece("back", Ship, before, 1150.0, 1200.0);
            back.ExplicitEndUT = Undock;
            back.OrbitSegments.Add(Segment(after, 1200.0, Undock));
            tree.Recordings["back"] = back;
            tree.BranchPoints.Find(b => b.Type == BranchPointType.Undock).ParentRecordingIds = new List<string> { "back" };
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "eva", Type = BranchPointType.EVA, UT = 1100.0, ParentRecordingIds = new List<string> { "pair" },
                ChildRecordingIds = new List<string> { "out", "kerbal" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "board", Type = BranchPointType.Board, UT = 1150.0, ParentRecordingIds = new List<string> { "out", "kerbal" },
                ChildRecordingIds = new List<string> { "back" },
            });
            StationMeetingPoint meeting = Meeting(tree, before, Dock);
            Assert.True(meeting.HasLeft);
            Assert.Equal(StationOrbitClass.Match, Judge(meeting, after, 9000.0).Class);
        }

        // The kept reading of a mission's station is asked by the whole meeting.
        [Fact]
        public void AMeetingLeftOnAnotherOrbit_IsAnotherMeeting()
        {
            StationMeetingPoint a = Meeting(Tree(5.0, true, out TwoBodyOrbit before, out _), before, End);
            StationMeetingPoint b = Meeting(Tree(9.0, true, out before, out _), before, End);
            Assert.True(StationLockMemo.SameMeeting(a, a));
            Assert.False(StationLockMemo.SameMeeting(a, b));
            b = a;
            b.HasLeft = false;
            Assert.False(StationLockMemo.SameMeeting(a, b));
        }

        [Fact]
        public void AStationPushedAfterTheRecordings_HasMoved()
        {
            StationMeetingPoint meeting = Meeting(Tree(60.0, true, out TwoBodyOrbit before, out TwoBodyOrbit after), before, End);
            StationOrbitMatchResult r = Judge(meeting, Pushed(after, 8000.0, 5.0), 9000.0);
            Assert.Equal(StationOrbitClass.Moved, r.Class);
            Assert.False(r.AsLeft);
        }

        [Fact]
        public void ALaterFlightOfTheStationInTheSameTree_IsThePlayersOwnPush()
        {
            RecordingTree tree = Tree(0.0, true, out TwoBodyOrbit before, out TwoBodyOrbit after);
            TwoBodyOrbit flown = Pushed(after, 5000.0, 40.0);
            tree.Recordings["later"] = Piece("later", Station, flown, 5000.0, 6000.0);
            StationMeetingPoint meeting = Meeting(tree, before, End);
            Assert.Equal(End, meeting.LeftUT);
            Assert.Equal(StationOrbitClass.Moved, Judge(meeting, flown, 9000.0).Class);
            Assert.Equal(StationOrbitClass.Match, Judge(meeting, after, 9000.0).Class);

            // A loop that repeats that flight too has it as part of the flight.
            Assert.Equal(StationOrbitClass.Match, Judge(Meeting(tree, before, 6000.0), flown, 9000.0).Class);
        }

        [Fact]
        public void ALoopCutAtTheDock_StillKnowsThePushOfItsUndock()
        {
            StationMeetingPoint meeting = Meeting(Tree(5.0, true, out TwoBodyOrbit before, out TwoBodyOrbit after), before, Dock);
            Assert.Equal(Undock + StationLeftOrbit.UndockSettleSeconds, meeting.LeftUT);
            Assert.Equal(StationOrbitClass.Match, Judge(meeting, after, 9000.0).Class);
        }

        [Theory]
        [InlineData(2200.0, true, 2.0)]
        [InlineData(20.0, true, 0.4)] // a station that flies 20 m/s round a small moon
        [InlineData(20.0, false, 2.0)] // the push of the undock is not in the reading
        public void TheSpeedLimitIsTheSmallerOfTheTwo(double speed, bool alone, double limit)
            => Assert.Equal(limit, StationOrbitMatch.SpeedLimit(new StationMeetingPoint
                { HasLeft = true, LeftAlone = alone, LeftVelocity = new Vector3d(speed, 0, 0) }), 6);

        // ------------------------------------------------------------------ the recorded flights

        // In every committed save with a dock in orbit, the save's own station, which nobody touched after the
        // recording, is on the orbit on which the recordings leave it.
        [Fact]
        public void EveryRecordedStationNobodyTouched_IsOnTheOrbitItWasLeftOn()
        {
            var rows = new List<string>();
            var bad = new List<string>();
            foreach (string saveDir in Directory.GetDirectories(FixtureCorpus.HarnessSavesRoot()).OrderBy(d => d, StringComparer.Ordinal))
                foreach (ConfigNode node in FixtureCorpus.ScenarioNode(saveDir)?.GetNodes("RECORDING_TREE") ?? new ConfigNode[0])
                    if (node.GetValue("isActive") != "True" && node.ToString().Contains("targetVesselPid"))
                        ReadDocks(Path.GetFileName(saveDir), node.GetValue("id"), rows, bad);
            Assert.True(rows.Count >= 20, "docks read: " + rows.Count + "\n" + string.Join("\n", rows));
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        private static void ReadDocks(string save, string treeId, List<string> rows, List<string> bad)
        {
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load(save, treeId);
            var windows = new Dictionary<int, Window>();
            for (int i = 0; i < f.Committed.Count; i++)
                windows[i] = new Window(f.Committed[i].StartUT, f.Committed[i].EndUT);
            foreach (BranchPoint b in f.Tree.BranchPoints)
            {
                if (b.Type != BranchPointType.Dock || !f.Source.Live.TryGetValue(b.TargetVesselPersistentId, out StationLiveOrbit live)
                    || live.OnSurface)
                    continue;
                var dock = new StationMeetingCandidate
                {
                    Origin = StationMeetingOrigin.DockBranchPoint, StationPid = b.TargetVesselPersistentId, StationGuid = b.TargetVesselGuid,
                    Carrier = f.Tree.Recordings[b.ParentRecordingIds[0]], UT = b.UT, BranchPointId = b.Id,
                    DockedStack = f.Tree.Recordings[b.ChildRecordingIds[0]],
                };
                // The planets this source does not know are read by StationSpeedFixtureTests.
                if (!StationMeetingDiagnostic.TryReadMeetingPoint(dock, f.Tree, windows, f.Source.BodyRotationOf, out StationMeetingPoint m))
                    continue;
                // Judged by where it was left alone.
                StationMeetingPoint left = m;
                left.Inertial = m.LeftInertial;
                left.InertialVelocity = m.LeftVelocity;
                left.UT = m.LeftUT;
                left.HasVelocity = m.HasLeft;
                left.HasSettledVelocity = left.HasLeft = false;
                StationOrbitMatchResult r = StationOrbitMatch.Classify(left, null, live);
                rows.Add(save + " " + Num(b.UT) + " left at " + Num(m.LeftUT) + ": " + r.Class + ", " + Num(r.MissDistanceMeters)
                    + " m, " + Num(r.SpeedDeltaMetersPerSecond) + " m/s");
                // One station was docked with again by a flight of another tree: 148 m, 0.84 m/s.
                if (!m.HasLeft || r.Class != StationOrbitClass.Match || !(r.MissDistanceMeters < 200.0) || !(r.SpeedDeltaMetersPerSecond < 1.0)
                    || StationOrbitMatch.Classify(m, null, live).Class != StationOrbitClass.Match)
                    bad.Add(rows[rows.Count - 1]);
            }
        }
    }
}
