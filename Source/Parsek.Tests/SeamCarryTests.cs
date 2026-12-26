using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The seam between two recordings (<see cref="SeamCarry"/>, todos SHIPS-BLINK-AT-DOCK-SEAM and
    /// SHIP-GONE-IN-A-CHAIN-PAUSE): which recordings end at one, how long their ghost is drawn on, and where.
    /// </summary>
    [Collection("Sequential")]
    public class SeamCarryTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SeamCarryTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, double start, double end)
            => new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "tree", ChainIndex = -1,
                ExplicitStartUT = start, ExplicitEndUT = end,
            };

        private static Recording Piece(string id, double start, double end, int chainIndex, string chain = "chain")
        {
            Recording rec = Rec(id, start, end);
            rec.ChainId = chain;
            rec.ChainIndex = chainIndex;
            return rec;
        }

        private static Recording Parent(string id, double start, double end, string branchPoint)
        {
            Recording rec = Rec(id, start, end);
            rec.ChildBranchPointId = branchPoint;
            return rec;
        }

        private static Recording Child(string id, double start, double end, string branchPoint)
        {
            Recording rec = Rec(id, start, end);
            rec.ParentBranchPointId = branchPoint;
            return rec;
        }

        private static List<SeamCarryLink> Links(params Recording[] recordings) => SeamCarry.BuildLinks(recordings);

        // ---- which recordings end at a seam ----

        [Fact]
        public void Undock_BothShipsAreSuccessors_UntilTheLastOneStarts()
        {
            SeamCarryLink link = Assert.Single(Links(
                Parent("stack", 100, 200, "bp"), Child("ship", 200.04, 300, "bp"), Child("station", 200.06, 400, "bp")));

            Assert.Equal(0, link.From);
            Assert.Equal(new[] { 1, 2 }, link.Successors);
            Assert.Equal(200.06, link.UntilUT, 6);
            Assert.True(link.WaitsForBuild);
        }

        [Fact]
        public void Dock_BothShipsGoOnInTheOneStack()
        {
            List<SeamCarryLink> links = Links(
                Parent("ship", 100, 200, "bp"), Parent("station", 50, 200.02, "bp"), Child("stack", 200.04, 300, "bp"));

            Assert.Equal(new[] { 0, 1 }, links.Select(l => l.From));
            Assert.All(links, l => Assert.Equal(new[] { 2 }, l.Successors));
        }

        [Fact]
        public void Children_WithoutAnyPause_StillWaitForTheirGhosts()
        {
            Assert.True(Assert.Single(Links(Parent("stack", 100, 200, "bp"), Child("ship", 200, 300, "bp"))).WaitsForBuild);
        }

        [Fact]
        public void Branch_NoSeam_DebrisAlone_FarStart_OtherTree_Destroyed()
        {
            Recording debris = Child("debris", 200.04, 300, "bp");
            debris.IsDebris = true;
            Assert.Empty(Links(Parent("stack", 100, 200, "bp"), debris));

            // A switch made much later opens its branch far past the end: the continuation coast draws that.
            Assert.Empty(Links(Parent("stack", 100, 200, "bp"), Child("ship", 200.6, 300, "bp")));

            Recording elsewhere = Child("ship", 200.04, 300, "bp");
            elsewhere.TreeId = "other";
            Assert.Empty(Links(Parent("stack", 100, 200, "bp"), elsewhere));

            Recording wreck = Parent("stack", 100, 200, "bp");
            wreck.TerminalStateValue = TerminalState.Destroyed;
            Assert.Empty(Links(wreck, Child("ship", 200.04, 300, "bp")));
        }

        [Fact]
        public void Chain_AShortPauseIsCarried_ALongerOneStands_AContiguousOrVeryLongOneIsNeither()
        {
            SeamCarryLink carried = Assert.Single(Links(Piece("a", 100, 200, 0), Piece("b", 200.12, 300, 1)));
            Assert.Equal(new[] { 1 }, carried.Successors);
            Assert.False(carried.WaitsForBuild);
            Assert.Equal(200.12, carried.UntilUT, 6);

            SeamCarryLink standing = Assert.Single(Links(Piece("a", 100, 200, 0), Piece("b", 203, 300, 1)));
            Assert.Null(standing.Successors);
            Assert.Equal(203, standing.UntilUT, 6);

            Assert.Empty(Links(Piece("a", 100, 200, 0), Piece("b", 200, 300, 1)));
            Assert.Empty(Links(Piece("a", 100, 200, 0), Piece("b", 205.5, 300, 1)));
        }

        [Fact]
        public void Chain_TheNextPieceIsTheLowestIndexAbove_OnTheSameBranch()
        {
            Recording otherBranch = Piece("side", 200.1, 300, 1);
            otherBranch.ChainBranch = 1;
            SeamCarryLink link = Assert.Single(Links(
                Piece("c", 300, 400, 5), otherBranch, Piece("b", 200.2, 300, 3), Piece("a", 100, 200, 0)));

            Assert.Equal(3, link.From);
            Assert.Equal(new[] { 2 }, link.Successors);
        }

        // ---- how long ----

        [Theory]
        // ut, waits, drawn, expected (last sample 200, successors from 200.1)
        [InlineData(200.0, true, false, false)]
        [InlineData(200.05, true, false, true)]
        [InlineData(200.05, false, false, true)]
        [InlineData(200.05, true, true, true)]      // before their first sample nothing of theirs is current
        [InlineData(200.1, false, false, false)]
        [InlineData(200.1, true, false, true)]
        [InlineData(200.3, true, true, false)]
        [InlineData(200.59, true, false, true)]
        [InlineData(200.61, true, false, false)]
        public void IsCarried_TruthTable(double ut, bool waits, bool drawn, bool expected)
        {
            Assert.Equal(expected, SeamCarry.IsCarried(ut, 200.0, 200.1, waits, drawn));
        }

        [Fact]
        public void IsCarried_UnknownEnd_No() => Assert.False(SeamCarry.IsCarried(201, 200, double.NaN, true, false));

        [Theory]
        [InlineData(200.0, 0.0, 1.0)]       // no known pause: the bridge as it was
        [InlineData(200.0, 200.2, 1.2)]
        [InlineData(200.0, 204.0, 5.0)]
        [InlineData(200.0, 190.0, 1.0)]
        public void StandingSeconds_IsThePauseAndAMomentForTheBuild(double endUT, double untilUT, double expected)
        {
            Assert.Equal(expected, SeamCarry.StandingSeconds(endUT, untilUT), 6);
        }

        // ---- from where ----

        [Theory]
        [InlineData(199.95, 200.0, 199.95)]     // the end lies a moment after the last sample
        [InlineData(200.0, 200.0, 200.0)]
        [InlineData(150.0, 200.0, 200.0)]       // nothing authored near the end
        public void BaseUT_IsTheLastSample(double lastPointUT, double endUT, double expected)
        {
            var traj = new MockTrajectory().WithTimeRange(100, lastPointUT);
            traj.EndUTOverride = endUT;
            Assert.Equal(expected, SeamCarry.BaseUT(traj), 6);
        }

        [Fact]
        public void BaseUT_AnOrbitSegmentPastTheLastPointCounts()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 150);
            traj.EndUTOverride = 200;
            traj.OrbitSegments.Add(new OrbitSegment { startUT = 150, endUT = 199.9, bodyName = "Kerbin" });
            Assert.Equal(199.9, SeamCarry.BaseUT(traj), 6);
        }

        // ---- where to ----

        [Fact]
        public void Offset_GoesOnAtTheSpeedBeforeTheEnd()
        {
            Vector3d offset = SeamCarry.Offset(new Vector3d(10, 0, 5), new Vector3d(30, 0, 5), 0.1, 0.25);
            Assert.Equal(50.0, offset.x, 6);
            Assert.Equal(0.0, offset.y, 6);
            Assert.Equal(0.0, offset.z, 6);
        }

        [Theory]
        [InlineData(0.0, 0.2)]
        [InlineData(0.1, 0.0)]
        [InlineData(double.NaN, 0.2)]
        public void Offset_NoMotionKnown_StaysWhereItIs(double baseline, double carry)
        {
            Assert.Equal(0.0, SeamCarry.Offset(Vector3d.zero, new Vector3d(1, 1, 1), baseline, carry).magnitude, 9);
        }

        [Fact]
        public void Offset_NotFinite_StaysWhereItIs()
        {
            Assert.Equal(0.0, SeamCarry.Offset(
                new Vector3d(double.NaN, 0, 0), new Vector3d(1, 1, 1), 0.1, 0.2).magnitude, 9);
        }

        // ---- the table ----

        [Fact]
        public void Table_StampsTheEndingRow_AndReadsTheListAgainWhenItChanges()
        {
            var recordings = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200.04, 300, "bp") };
            var table = new SeamCarryTable();

            var flags = new TrajectoryPlaybackFlags[2];
            table.Stamp(flags, recordings, 1);
            table.Stamp(flags, recordings, 1);
            Assert.Equal(new[] { 1 }, flags[0].seamSuccessors);
            Assert.Equal(200.04, flags[0].seamUntilUT, 6);
            Assert.True(flags[0].seamWaitsForBuild);
            Assert.Null(flags[1].seamSuccessors);
            Assert.Single(logLines, l => l.Contains("[SeamCarry]") && l.Contains("links=1 recordings=2"));

            recordings[1].IsDebris = true;
            flags = new TrajectoryPlaybackFlags[2];
            table.Stamp(flags, recordings, 2);
            Assert.Null(flags[0].seamSuccessors);
            Assert.Contains(logLines, l => l.Contains("[SeamCarry]") && l.Contains("links=0 recordings=2"));
        }

        [Fact]
        public void Table_MoreLinksThanFlags_IsHarmless()
        {
            var recordings = new List<Recording>
            {
                Rec("x", 0, 1), Parent("stack", 100, 200, "bp"), Child("ship", 200.04, 300, "bp"),
            };
            var flags = new TrajectoryPlaybackFlags[1];
            new SeamCarryTable().Stamp(flags, recordings, 1);
            Assert.Null(flags[0].seamSuccessors);
        }

        // ---- a hole in a watched ghost's path (todo WATCH-ENDS-ON-ONE-HIDDEN-FRAME) ----

        private static TrajectoryPoint Pt(double ut) => new TrajectoryPoint
        {
            ut = ut, latitude = 1, longitude = 2, altitude = 5000, bodyName = "Kerbin",
            rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = double.NaN,
        };

        private static MockTrajectory ProbeWithHole(double holeStart, double holeEnd)
        {
            var traj = new MockTrajectory { RecordingId = "probe", VesselName = "Probe", ParentAnchorRecordingId = "carrier" };
            foreach (var span in new[] { new[] { 100, holeStart }, new[] { holeEnd, 300 } })
            {
                traj.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, startUT = span[0], endUT = span[1],
                    frames = new List<TrajectoryPoint> { Pt(span[0]), Pt(span[1]) },
                });
                traj.Points.Add(Pt(span[0]));
                traj.Points.Add(Pt(span[1]));
            }
            return traj;
        }

        [Theory]
        // hole of the path, watched, the watch ends
        [InlineData(202.0, true, false)]
        [InlineData(204.5, true, true)]
        [InlineData(202.0, false, false)]
        public void HoleInAWatchedPath_EndsTheWatchOnlyWhenItIsLong(double holeEnd, bool watched, bool ends)
        {
            MockTrajectory traj = ProbeWithHole(200, holeEnd);
            var engine = new GhostPlaybackEngine(null);
            var actions = new List<CameraActionType>();
            engine.OnLoopCameraAction += e => actions.Add(e.Action);

            Assert.True(engine.TryHandleParentAnchoredDebrisCoverageRetiredForTesting(
                0, traj, new GhostPlaybackState(), 200.8, 200.8, 1f, watched, out bool active));

            Assert.False(active);
            Assert.Equal(ends ? new[] { CameraActionType.ExitWatch } : new CameraActionType[0], actions);
            Assert.Equal(watched && !ends, logLines.Any(l => l.Contains("watch kept") && l.Contains("returnUT=202")));
        }

        [Fact]
        public void CoverageReturn_TheEarliestOne_NeverAtOrPastTheEnd()
        {
            MockTrajectory traj = ProbeWithHole(200, 202);
            Assert.True(GhostPlaybackEngine.TryFindCoverageReturn(traj, 200.8, out double returnUT));
            Assert.Equal(202.0, returnUT, 6);
            // Past the last section nothing begins again.
            Assert.False(GhostPlaybackEngine.TryFindCoverageReturn(traj, 301, out _));
            Assert.False(GhostPlaybackEngine.TryFindCoverageReturn(null, 301, out _));
        }
    }
}
