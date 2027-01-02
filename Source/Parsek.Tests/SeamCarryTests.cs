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
        public void GoesOn_WhereAnotherRecordingTakesTheShipOver()
        {
            Recording destroyed = Parent("lost", 100, 200, "bp2");
            destroyed.TerminalStateValue = TerminalState.Destroyed;
            foreach (Recording rec in new[] {
                Piece("first", 100, 200, 0), Piece("second", 200.1, 300, 1), Piece("afterAPause", 303, 400, 2),
                destroyed, Child("wreck", 200, 300, "bp2") })
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.True(SeamCarryTable.GoesOn(0));
            // A pause nobody recorded, the last piece, a lost ship whose piece has nothing to draw, a row that is not there.
            Assert.False(SeamCarryTable.GoesOn(1));
            Assert.False(SeamCarryTable.GoesOn(2));
            Assert.False(SeamCarryTable.GoesOn(3));
            Assert.False(SeamCarryTable.GoesOn(99));
        }

        // A predicted crash that a later flight flew past: the ship goes on. The same row of an older
        // split rule version is no such row, and a piece with nothing after it was lost.
        [Theory]
        [InlineData(4, true, true)]
        [InlineData(3, true, false)]
        [InlineData(4, false, false)]
        public void GoesOn_AfterAPredictedCrashThatWasFlownPast(int version, bool hasNext, bool goesOn)
        {
            Recording old = Piece("old", 100, 200, 0);
            old.TerminalStateValue = TerminalState.Destroyed;
            old.TerminalPredicted = true;
            old.SplitRuleVersion = version;
            RecordingStore.AddRecordingWithTreeForTesting(old);
            if (hasNext)
                RecordingStore.AddRecordingWithTreeForTesting(Piece("next", 200, 300, 1));
            Assert.Equal(goesOn, SeamCarryTable.GoesOn(0));
        }

        [Fact]
        public void GoesOn_WhereTheOptimizerCutOneFlight_WithNothingToCarry()
        {
            foreach (Recording rec in new[] {
                Piece("first", 100, 200, 0), Piece("second", 200, 300, 1), Piece("third", 300, 400, 2) })
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.True(SeamCarryTable.GoesOn(0));
            Assert.True(SeamCarryTable.GoesOn(1));
            Assert.False(SeamCarryTable.GoesOn(2));
            Assert.Empty(Links(Piece("a", 100, 200, 0), Piece("b", 200, 300, 1)));
        }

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
            // Lost for good; one that breaks up into a ship that flies on is BreakupCarriedPartsTests.
            Assert.Empty(Links(wreck, Child("ship", 200.04, 200.05, "bp")));
            Recording chained = Piece("a", 100, 200, 0);
            chained.TerminalStateValue = TerminalState.Destroyed;
            Assert.Empty(Links(chained, Piece("b", 200.12, 300, 1)));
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

        // catches: a landed ship gone from the ground five seconds after its piece ended, until the next one starts.
        [Theory]
        [InlineData(SegmentEnvironment.SurfaceStationary, null, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, null, true)]
        [InlineData(SegmentEnvironment.Atmospheric, null, false)]
        // Ended a moment after its touchdown.
        [InlineData(SegmentEnvironment.Atmospheric, TerminalState.Landed, true)]
        [InlineData(null, TerminalState.Splashed, true)]
        [InlineData(null, TerminalState.SubOrbital, false)]
        public void Chain_ALongPauseIsStoodThrough_OnTheGroundOnly(SegmentEnvironment? endsIn, TerminalState? terminal, bool stands)
        {
            Recording first = Piece("a", 100, 200, 0);
            if (endsIn.HasValue)
                first.TrackSections.Add(new TrackSection { startUT = 100, endUT = 200, environment = endsIn.Value });
            first.TerminalStateValue = terminal;
            List<SeamCarryLink> links = Links(first, Piece("b", 5000, 5100, 1));
            if (!stands)
            {
                Assert.Empty(links);
                return;
            }
            SeamCarryLink standing = Assert.Single(links);
            Assert.Null(standing.Successors);
            Assert.Equal(5000, standing.UntilUT, 6);
            Assert.Equal(5000, SeamCarry.NextStartUT(first.EndUT, standing.UntilUT), 6);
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
        [InlineData(200.0, 0.0, double.NaN)]       // no known pause
        [InlineData(200.0, 200.2, 200.2)]
        [InlineData(200.0, 5000.0, 5000.0)]
        [InlineData(200.0, 190.0, double.NaN)]
        public void NextStartUT_IsTheEndOfAKnownPause(double endUT, double untilUT, double expected)
        {
            Assert.Equal(expected, SeamCarry.NextStartUT(endUT, untilUT));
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

        // ---- seen from afar: the map, the Tracking Station and the Space Center hold the ship at its last sample ----

        private static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> Windows(params (double Start, double End)[] of)
            => of.Select((w, i) => (w, i)).ToDictionary(
                w => w.i, w => new GhostPlaybackLogic.LoopUnit.MemberWindow(w.w.Start, w.w.End));

        private static Recording Sampled(Recording rec, double lastSampleUT)
        {
            rec.Points = new List<TrajectoryPoint> { Pt(rec.StartUT), Pt(lastSampleUT) };
            return rec;
        }

        // catches: a hold from the end of the recording, which the map places nothing at when the last sample is before it.
        [Fact]
        public void Windows_CarryTheLastSample_AndTheFirstOneOfTheNextRecording()
        {
            var recs = new List<Recording>
            {
                Sampled(Parent("stack", 100, 200, "bp"), 199.98), Child("ship", 200.04, 300, "bp"), Child("station", 200.06, 400, "bp"),
            };
            var windows = MissionLoopUnitBuilder.WithSeams(Windows((100, 200), (200.04, 300), (200.06, 400)), recs);

            Assert.Equal(199.98, windows[0].SeamFromUT, 6);
            Assert.Equal(200.04, windows[0].SeamUntilUT, 6);
            Assert.Equal(200.0, windows[0].EndUT, 6);
            Assert.True(double.IsNaN(windows[1].SeamUntilUT));
        }

        // catches: a ship shown on after the mission cut it, or before a recording the mission leaves out.
        [Fact]
        public void Windows_NoSeam_WhereTheMissionCutsTheShip_OrLeavesTheNextRecordingOut()
        {
            var recs = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200.04, 300, "bp") };

            var cut = Windows((100, 150), (200.04, 300));
            Assert.Same(cut, MissionLoopUnitBuilder.WithSeams(cut, recs));
            var alone = Windows((100, 200));
            Assert.Same(alone, MissionLoopUnitBuilder.WithSeams(alone, recs));
            var leftOut = Windows((100, 200), (99, 99));
            Assert.Same(leftOut, MissionLoopUnitBuilder.WithSeams(leftOut, recs));
        }

        // ---- a ship that waits at the very end of a recording is drawn by the next ones alone ----

        private static int[] TakersOf(int row, List<Recording> recs, params (double Start, double End)[] windows)
            => MissionLoopUnitBuilder.WithSeams(Windows(windows), recs)[row].TakenOverBy;

        // catches: a wait at a cut of one flight, at a dock or at an undock that both recordings draw.
        [Fact]
        public void Windows_NameTheRecordingsThatHaveBegunWhereTheyEnd()
        {
            var cut = new List<Recording> { Piece("first", 100, 200, 0), Piece("second", 200, 300, 1) };
            Assert.Equal(new[] { 1 }, TakersOf(0, cut, (100, 200), (200, 300)));
            Assert.Null(TakersOf(1, cut, (100, 200), (200, 300)));
            var undock = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200, 300, "bp"), Child("station", 200, 400, "bp") };
            Assert.Equal(new[] { 1, 2 }, TakersOf(0, undock, (100, 200), (200, 300), (200, 400)));
            var dock = new List<Recording> { Parent("ship", 100, 200, "bp"), Parent("station", 50, 200, "bp"), Child("both", 200, 300, "bp") };
            Assert.Equal(new[] { 2 }, TakersOf(0, dock, (100, 200), (50, 200), (200, 300)));
            Assert.Equal(new[] { 2 }, TakersOf(1, dock, (100, 200), (50, 200), (200, 300)));
        }

        // catches: a ship gone where the mission cut it, before the next recording begins, or in place of its explosion.
        [Fact]
        public void Windows_NameNone_WhereTheShipIsCut_OrTheNextHasNotBegun_OrItWasLost()
        {
            var cut = new List<Recording> { Piece("first", 100, 200, 0), Piece("second", 200, 300, 1) };
            Assert.Null(TakersOf(0, cut, (100, 150), (200, 300)));
            Assert.Null(TakersOf(0, cut, (100, 200), (200, 200)));
            Assert.Null(TakersOf(0, cut, (100, 200), (250, 300)));
            var later = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200.04, 300, "bp") };
            Assert.Null(TakersOf(0, later, (100, 200), (200.04, 300)));
            // The kerbal who climbed out has begun, the ship not yet.
            var climbsOut = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("kerbal", 200, 300, "bp"), Child("ship", 200.02, 300, "bp") };
            Assert.Null(TakersOf(0, climbsOut, (100, 200), (200, 300), (200.02, 300)));
            var lost = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200, 300, "bp") };
            lost[0].TerminalStateValue = TerminalState.Destroyed;
            lost[1].Points = new List<TrajectoryPoint> { Pt(200), Pt(300) };
            Assert.Null(TakersOf(0, lost, (100, 200), (200, 300)));
        }

        // catches: a ship drawn past the end of its recording that stays beside the next one.
        [Fact]
        public void Windows_OfAShipDrawnOn_NameTheRecordingItIsDrawnUpTo()
        {
            var recs = new List<Recording> { Rec("first", 100, 200), Rec("second", 250, 300) };
            var windows = Windows((100, 200), (250, 300));
            windows[0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100, 250, 200, "second");
            Assert.Equal(new[] { 1 }, MissionLoopUnitBuilder.WithSeams(windows, recs)[0].TakenOverBy);
        }

        private static GhostPlaybackLogic.LoopUnit UndockUnit(out List<Recording> recs, double overlapCadence = double.NaN)
        {
            recs = new List<Recording> { Parent("stack", 100, 200, "bp"), Child("ship", 200, 300, "bp"), Child("station", 200, 300, "bp") };
            return new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1, 2 }, 100.0, 300.0, 1000.0, 5000.0,
                double.IsNaN(overlapCadence) ? 1000.0 : overlapCadence,
                MissionLoopUnitBuilder.WithSeams(Windows((100, 200), (200, 300), (200, 300)), recs));
        }

        // catches: a gap while the next ghosts are built, one of two next ships left out of the question, and a member that goes
        // off where nobody draws its ship.
        [Theory]
        // clock, drawn itself, drawn next rows, rows that are not played, taken over
        [InlineData(200.0, false, "", "", true)]
        [InlineData(200.0, true, "", "", false)]
        [InlineData(200.0, true, "1", "", false)]
        [InlineData(200.0, true, "1,2", "", true)]
        [InlineData(200.0, true, "1", "2", true)]
        [InlineData(200.0, false, "", "1,2", false)]
        [InlineData(199.9, false, "1,2", "", false)]
        [InlineData(200.1, false, "1,2", "", false)]
        public void AMemberAtItsEnd_IsTakenOver_OnceTheNextOnesAreDrawn(
            double loopUT, bool itself, string drawn, string notPlayed, bool expected)
        {
            GhostPlaybackLogic.LoopUnit unit = UndockUnit(out List<Recording> recs);
            bool Has(string rows, int row) => rows.Split(',').Contains(row.ToString());
            Assert.Equal(expected, GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, 0, 5100.0, loopUT, recs, null, itself,
                row => Has(notPlayed, row), row => Has(drawn, row)));
        }

        // catches: a next recording whose first sample is later, which draws nothing yet.
        [Fact]
        public void AMemberAtItsEnd_IsNotTakenOver_BeforeTheNextOneHasItsFirstSample()
        {
            GhostPlaybackLogic.LoopUnit unit = UndockUnit(out List<Recording> recs);
            // One of the two is enough.
            recs[2].Points = new List<TrajectoryPoint> { Pt(200.5), Pt(300) };
            Assert.True(PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recs[2]) > 200.0);
            Assert.False(GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, 0, 5100.0, 200.0, recs, null, false, null, null));
        }

        // catches: a mission launched again before it is over, whose copies each have a clock that never stands.
        [Fact]
        public void AMemberOfOverlappingCopies_IsNeverTakenOver()
        {
            GhostPlaybackLogic.LoopUnit unit = UndockUnit(out List<Recording> recs, overlapCadence: 50.0);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.False(GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, 0, 5100.0, 200.0, recs, null, false, null, null));
        }

        // catches: the rows of a further ship asked about the committed rows in their old places.
        [Fact]
        public void TheNextRows_MoveWithTheUnit()
        {
            GhostPlaybackLogic.LoopUnit unit = UndockUnit(out _);
            Assert.Equal(new[] { 1, 2 }, unit.TakenOverAtItsEnd(0, 200.0));
            Assert.Null(unit.TakenOverAtItsEnd(1, 200.0));
            Assert.Equal(new[] { 8, 9 }, unit.WithRowsMoved(7).TakenOverAtItsEnd(7, 200.0));
            Assert.Equal(new[] { 10, 11 }, unit.WithRowsMoved(7).WithRowsMoved(2).TakenOverAtItsEnd(9, 200.0));
        }

        [Theory]
        // loop clock, hidden before, expected clock (NaN: still hidden)
        [InlineData(199.97, 199.97)]
        [InlineData(199.99, 199.98)] // past its last sample, before its end
        [InlineData(200.03, 199.98)] // past its end
        [InlineData(200.05, double.NaN)]
        public void LoopMember_IsHeld_OnlyUntilTheNextRecordingStarts(double loopUT, double expected)
        {
            var recs = new List<Recording>
            {
                Sampled(Parent("stack", 100, 200, "bp"), 199.98), Child("ship", 200.04, 300, "bp"),
            };
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, 100.0, 300.0, 1000.0, 5000.0, 1000.0,
                MissionLoopUnitBuilder.WithSeams(Windows((100, 200), (200.04, 300)), recs));
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [0] = unit }, new Dictionary<int, int> { [0] = 0, [1] = 0 });

            double ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 100.0, 200.0, 5000.0 + loopUT - 100.0, units, out bool hidden);

            Assert.Equal(double.IsNaN(expected), hidden);
            if (!hidden)
                Assert.Equal(expected, ut, 6);
        }

        [Fact]
        public void ReplayOnTheGameClock_IsHeld_OnTheMapToo()
        {
            RecordingStore.AddCommittedInternal(Sampled(Parent("stack", 100, 200, "bp"), 199.98));
            RecordingStore.AddCommittedInternal(Child("ship", 200.04, 300, "bp"));

            Assert.True(SeamCarryTable.TryHold(0, 200.0, 200.02, out double heldUT));
            Assert.Equal(199.98, heldUT, 6);
            Assert.False(SeamCarryTable.TryHold(0, 200.0, 200.04, out _));
            Assert.False(SeamCarryTable.TryHold(0, 200.0, 150.0, out _));
            Assert.False(SeamCarryTable.TryHold(1, 300.0, 300.02, out _));

            double ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 100.0, 200.0, 200.02, GhostPlaybackLogic.LoopUnitSet.Empty, out bool hidden);
            Assert.False(hidden);
            Assert.Equal(199.98, ut, 6);

            // Beside its own real ship the map draws a ghost only for a loop: no hold.
            RecordingStore.CommittedRecordings[0].VesselSpawned = true;
            Assert.False(SeamCarryTable.TryHold(0, 200.0, 200.02, out _));
        }

        // catches: a ship gone from the map while the first section of its next recording is still empty.
        [Fact]
        public void NextRecordingWithoutASampleYet_ShipIsHeldUntilItHasOne()
        {
            Recording ship = Child("ship", 200.02, 300, "bp");
            double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(ship);
            ship.Points.Clear();
            ship.Points.Add(new TrajectoryPoint { ut = startUT + 0.04, bodyName = "Kerbin" });
            ship.Points.Add(new TrajectoryPoint { ut = 300, bodyName = "Kerbin" });
            ship.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = startUT, endUT = startUT + 0.04,
                checkpoints = new List<OrbitSegment> { new OrbitSegment { startUT = startUT, endUT = startUT + 0.04, bodyName = "Kerbin" } },
            });

            SeamCarryLink link = Assert.Single(Links(Sampled(Parent("stack", 100, 200, "bp"), 199.98), ship));

            Assert.Equal(startUT + 0.04, link.FirstUT, 6);
        }

        // The Space Center's loop needs a running game: it asks both answers.
        [Fact]
        public void SpaceCenter_AsksBothAnswers()
        {
            string source = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekKSC.cs"));
            Assert.Contains("GhostPlaybackLogic.HoldAtSeam(unit, i, ref decision, ref spanLoopUT);", source);
            Assert.Contains("SeamCarryTable.TryHold(i, rec.EndUT, currentUT, out double heldUT)", source);
        }

        // catches: the first ship's ghosts taken for the ones that take over a further ship.
        [Fact]
        public void FurtherShips_EachGoesOnInItsOwnRows()
        {
            Recording stack = Parent("stack", 100, 200, "bp"), ship = Child("ship", 200.04, 300, "bp");
            List<SeamCarryLink> links = Links(stack, ship, stack.CreateShipRow(1), ship.CreateShipRow(1));

            Assert.Equal(new[] { 0, 2 }, links.Select(l => l.From));
            Assert.Equal(new[] { 1 }, links[0].Successors);
            Assert.Equal(new[] { 3 }, links[1].Successors);
        }

        [Fact]
        public void FurtherShips_AreStampedAfterTheRecordings()
        {
            Recording stack = Parent("stack", 100, 200, "bp"), ship = Child("ship", 200.04, 300, "bp");
            RecordingStore.AddCommittedInternal(stack);
            RecordingStore.AddCommittedInternal(ship);
            try
            {
                var before = new TrajectoryPlaybackFlags[2];
                SeamCarryTable.StampRows(before);
                Assert.Equal(new[] { 1 }, before[0].seamSuccessors);

                PlaybackRows.Publish(new ShipRows(new List<Recording> { stack.CreateShipRow(1), ship.CreateShipRow(1) }));
                var flags = new TrajectoryPlaybackFlags[4];
                SeamCarryTable.StampRows(flags);
                Assert.Equal(new[] { 1 }, flags[0].seamSuccessors);
                Assert.Equal(new[] { 3 }, flags[2].seamSuccessors);
                Assert.Equal(200.04, flags[2].seamUntilUT, 6);
            }
            finally
            {
                PlaybackRows.Clear();
            }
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
