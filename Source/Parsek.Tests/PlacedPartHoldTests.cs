using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The placed-part hold (todo PLACED-PART-GHOST-LATE-START): a part a kerbal placed on the
    /// ground whose recording starts at the placement but whose first playable sample comes
    /// later is drawn standing at that sample from the placement on. Shape taken from the
    /// 2026-12-11 Minmus 9 members: placed at 28009413.38, first section (SurfaceStationary)
    /// from 28009563.50.
    /// </summary>
    [Collection("Sequential")]
    public class PlacedPartHoldTests : IDisposable
    {
        private const double PlacedUT = 28009413.38;
        private const double FirstSampleUT = 28009563.50;
        private const string TreeId = "tree-minmus9";
        private const string PlacedBpId = "bp-placed";

        public PlacedPartHoldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static List<TrackSection> Sections(SegmentEnvironment env) => new List<TrackSection>
        {
            new TrackSection
            {
                startUT = FirstSampleUT, endUT = FirstSampleUT + 44.24,
                environment = env, referenceFrame = ReferenceFrame.Absolute,
            },
        };

        private static Recording PlacedMember(string branchPointId = PlacedBpId) => new Recording
        {
            RecordingId = "rec-solar",
            VesselName = "OX-STAT-PD Photovoltaic Panel",
            TreeId = TreeId,
            ParentBranchPointId = branchPointId,
            ExplicitStartUT = PlacedUT,
            TrackSections = Sections(SegmentEnvironment.SurfaceStationary),
            Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = FirstSampleUT, bodyName = "Minmus" },
                new TrajectoryPoint { ut = FirstSampleUT + 44.24, bodyName = "Minmus" },
            },
        };

        private static RecordingTree TreeWith(Recording member, BranchPointType type)
        {
            var tree = new RecordingTree { Id = TreeId, TreeName = "Minmus 9" };
            tree.BranchPoints.Add(new BranchPoint { Id = PlacedBpId, UT = PlacedUT, Type = type });
            tree.Recordings[member.RecordingId] = member;
            return tree;
        }

        // ------------------------------------------------------------------ pure window

        [Fact]
        public void Window_HoldsFromThePlacementUntilTheFirstSample()
        {
            Assert.True(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, PlacedUT, PlacedUT, FirstSampleUT));
            Assert.True(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, FirstSampleUT - 0.01, PlacedUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, FirstSampleUT, PlacedUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, PlacedUT - 0.01, PlacedUT, FirstSampleUT));
        }

        [Fact]
        public void Window_RefusesANonPlacedPartAnAirborneFirstSampleNoGapAndNonFiniteValues()
        {
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(false, true, PlacedUT + 1, PlacedUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, false, PlacedUT + 1, PlacedUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, FirstSampleUT, FirstSampleUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, double.NaN, PlacedUT, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, PlacedUT + 1, double.NaN, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsInPlacedPartHoldWindow(true, true, PlacedUT + 1, PlacedUT, double.PositiveInfinity));
        }

        [Theory]
        [InlineData(SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, true)]
        [InlineData(SegmentEnvironment.Atmospheric, false)]
        [InlineData(SegmentEnvironment.ExoBallistic, false)]
        [InlineData(SegmentEnvironment.Approach, false)]
        public void FirstSampleOnSurface_ReadsTheSectionHoldingTheFirstSample(SegmentEnvironment env, bool expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.IsFirstSampleOnSurface(Sections(env), FirstSampleUT));
        }

        [Fact]
        public void FirstSampleOnSurface_FalseWithNoSectionCoveringIt()
        {
            Assert.False(GhostPlaybackLogic.IsFirstSampleOnSurface(null, FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsFirstSampleOnSurface(new List<TrackSection>(), FirstSampleUT));
            Assert.False(GhostPlaybackLogic.IsFirstSampleOnSurface(
                Sections(SegmentEnvironment.SurfaceStationary), FirstSampleUT - 10.0));
        }

        // ------------------------------------------------------------------ host predicate

        [Fact]
        public void HostPredicate_TrueOnlyForACommittedGroundPartPlacedMember()
        {
            Recording member = PlacedMember();
            Assert.False(GroundPartPlacement.IsCommittedPlacedPartMember(member));

            RecordingStore.AddCommittedTreeForTesting(TreeWith(member, BranchPointType.GroundPartPlaced));
            Assert.True(GroundPartPlacement.IsCommittedPlacedPartMember(member));

            Assert.False(GroundPartPlacement.IsCommittedPlacedPartMember(PlacedMember("bp-other")));
            Assert.False(GroundPartPlacement.IsCommittedPlacedPartMember(null));
            Assert.False(GroundPartPlacement.IsCommittedPlacedPartMember(new MockTrajectory()));
        }

        [Fact]
        public void HostPredicate_FalseForAnEvaBranchChild()
        {
            Recording member = PlacedMember();
            RecordingStore.AddCommittedTreeForTesting(TreeWith(member, BranchPointType.EVA));
            Assert.False(GroundPartPlacement.IsCommittedPlacedPartMember(member));
        }

        // ------------------------------------------------------------------ engine gate

        [Fact]
        public void Engine_HoldsTheMinmus9ShapeInsideTheGapOnly()
        {
            Recording member = PlacedMember();
            Assert.Equal(PlacedUT, member.StartUT);
            double activation = GhostPlaybackEngine.ResolveGhostActivationStartUT(member);
            Assert.Equal(FirstSampleUT, activation);

            var engine = new GhostPlaybackEngine(null);
            int asked = 0;
            engine.IsPlacedGroundPart = t => { asked++; return ReferenceEquals(t, member); };

            Assert.True(engine.IsInPlacedPartHold(member, PlacedUT + 60.0, activation));
            Assert.Equal(1, asked);

            // Outside the gap the host is never asked.
            Assert.False(engine.IsInPlacedPartHold(member, PlacedUT - 1.0, activation));
            Assert.False(engine.IsInPlacedPartHold(member, activation, activation));
            Assert.Equal(1, asked);

            // Another trajectory in the same gap is not a placed part.
            Recording other = PlacedMember();
            Assert.False(engine.IsInPlacedPartHold(other, PlacedUT + 60.0, activation));
        }

        [Fact]
        public void Loop_HoldsThePartAtItsFirstSampleFromItsPlacementOn()
        {
            Recording member = PlacedMember();
            var engine = new GhostPlaybackEngine(null);
            engine.IsPlacedGroundPart = t => ReferenceEquals(t, member);

            // The pass reaches the first sample 90.12 s from now: that is the live time it is drawn as at.
            double loopUT = PlacedUT + 60.0, liveUT = 5.0e8;
            var state = new GhostPlaybackState { loopTurnBackLiveUT = liveUT };
            Assert.True(engine.HoldPlacedPartOfLoop(3, member, 2, state, ref loopUT, ref liveUT));
            Assert.Equal(FirstSampleUT, loopUT);
            Assert.Equal(5.0e8 + 90.12, liveUT, 4);
            Assert.Equal(liveUT, state.loopTurnBackLiveUT);

            // Before the placement and from the first sample on the loop's clock is its own.
            foreach (double ut in new[] { PlacedUT - 1.0, FirstSampleUT, FirstSampleUT + 5.0 })
            {
                loopUT = ut;
                liveUT = 5.0e8;
                Assert.False(engine.HoldPlacedPartOfLoop(3, member, 2, null, ref loopUT, ref liveUT));
                Assert.Equal((ut, 5.0e8), (loopUT, liveUT));
            }

            loopUT = PlacedUT + 60.0;
            Assert.False(engine.HoldPlacedPartOfLoop(3, PlacedMember(), 2, null, ref loopUT, ref liveUT));
            Assert.Equal((PlacedUT + 60.0, 5.0e8), (loopUT, liveUT));
        }

        // catches: the held part's planet turn asked for at the frame's time again, which puts it off its place
        // in launches that change their laps, and a ghost built in the hold's first frame stamped with it.
        [Fact]
        public void Loop_TheHeldPartIsPlacedAsAtTheLiveTimeOfItsFirstSample()
        {
            string ghost = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost");
            string units = SourceScanText.ReadCode(System.IO.Path.Combine(ghost, "GhostPlaybackEngine.LoopUnits.cs"));
            int hold = units.IndexOf("HoldPlacedPartOfLoop(i, traj, unitCycle, state, ref spanLoopUT, ref drawnLiveUT)", StringComparison.Ordinal);
            Assert.True(hold > 0);
            int turn = units.IndexOf("unit.Launches.PlanetTurnSeconds(", hold, StringComparison.Ordinal);
            Assert.True(turn > hold);
            Assert.StartsWith("drawnLiveUT, spanLoopUT,",
                units.Substring(turn + "unit.Launches.PlanetTurnSeconds(".Length).TrimStart());
            string scope = SourceScanText.ReadCode(System.IO.Path.Combine(ghost, "GhostPlaybackEngine.LoopTurnBack.cs"));
            int move = scope.IndexOf("void MoveLoopTurnBackLiveUT(", StringComparison.Ordinal);
            Assert.True(move > 0);
            Assert.Contains("loopTurnBackScopeLiveUT = liveUT;", scope.Substring(move, Math.Min(400, scope.Length - move)));
        }

        [Fact]
        public void Engine_NoHoldWithoutTheHostOrForAnAirborneFirstSample()
        {
            Recording member = PlacedMember();
            double activation = GhostPlaybackEngine.ResolveGhostActivationStartUT(member);

            var engine = new GhostPlaybackEngine(null);
            Assert.False(engine.IsInPlacedPartHold(member, PlacedUT + 60.0, activation));

            engine.IsPlacedGroundPart = t => true;
            member.TrackSections = Sections(SegmentEnvironment.Atmospheric);
            Assert.False(engine.IsInPlacedPartHold(member, PlacedUT + 60.0, activation));
        }

        [Fact]
        public void Engine_NoHoldWhenTheRecordingStartsAtItsFirstSample()
        {
            Recording member = PlacedMember();
            member.ExplicitStartUT = double.NaN;
            double activation = GhostPlaybackEngine.ResolveGhostActivationStartUT(member);
            Assert.Equal(member.StartUT, activation);

            var engine = new GhostPlaybackEngine(null);
            engine.IsPlacedGroundPart = t => true;
            Assert.False(engine.IsInPlacedPartHold(member, activation - 1.0, activation));
        }
    }
}
