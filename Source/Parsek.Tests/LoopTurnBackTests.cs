using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOOP-BODY-FIXED-PHASE-MISMATCH, owner ruling 2026-12-09 "Burn stays with its orbit":
    /// in a looped replay an Absolute body-fixed stretch near a body the replayed set never lands
    /// on and never flies through the air of is turned back by the body's rotation over the replay
    /// offset, so it joins its on-rails conic on every cycle. Every other body keeps today's rules.
    ///
    /// The GA-2 cells use lane GA-2's host (minmus-orbit-recorded, V7M's loop). The arithmetic
    /// cells place a point the way the positioner does (<c>ShiftLongitudeDegrees</c> with the
    /// resolved shift, resolved against the body at the current UT) and compare it with the conic
    /// drawn at the loop UT (the point's inertial longitude at the recorded instant).
    /// </summary>
    [Collection("Sequential")]
    public class LoopTurnBackTests : IDisposable
    {
        private const double LoopOffsetSeconds = 1077471.259;
        private const double RelaunchUT = 1077505.699;
        private const double RecordedWarpOutUT = 277001.1;
        private const double MinmusSiderealSeconds = 40400.0;
        private const double KerbinSiderealSeconds = 21549.425;
        private const double WarpOutRadiusMeters = 98500.0;

        private readonly List<string> logLines = new List<string>();
        private double rotationPeriodSeconds = MinmusSiderealSeconds;

        public LoopTurnBackTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => rotationPeriodSeconds;
        }

        public void Dispose()
        {
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static CelestialBody FakeBody()
        {
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        private static TrajectoryPoint Pt(double ut, string body)
        {
            return new TrajectoryPoint { ut = ut, bodyName = body, latitude = 1.0, longitude = 2.0, altitude = 30000.0 };
        }

        private static TrackSection Section(SegmentEnvironment env, string body, double startUT, double endUT,
            ReferenceFrame frame = ReferenceFrame.Absolute)
        {
            var s = new TrackSection
            {
                environment = env,
                referenceFrame = frame,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint> { Pt(startUT, body), Pt(endUT, body) },
            };
            return s;
        }

        private static TrackSection CheckpointSection(SegmentEnvironment env, string body, double startUT, double endUT)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = startUT,
                endUT = endUT,
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = startUT, endUT = endUT, bodyName = body },
                },
            };
        }

        // GA-2's Kerbal X shape: Kerbin ascent through the air, transfer, Minmus capture burn
        // and orbit, ending Orbiting at Minmus.
        private static Recording Ga2LikeRecording()
        {
            var rec = new Recording
            {
                RecordingId = "ga2-kerbalx",
                VesselName = "Kerbal X",
                TerminalStateValue = TerminalState.Orbiting,
                EndpointBodyName = "Minmus",
            };
            rec.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Kerbin", 0, 10));
            rec.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, "Kerbin", 10, 100));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, "Kerbin", 100, 200));
            rec.TrackSections.Add(CheckpointSection(SegmentEnvironment.ExoBallistic, "Kerbin", 200, 250000));
            rec.TrackSections.Add(CheckpointSection(SegmentEnvironment.ExoBallistic, "Minmus", 250000, 277001.1));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, "Minmus", 277001.1, 277204.4));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, "Minmus", 277204.4, 277300));
            return rec;
        }

        private static LoopTurnBackBodies BodiesOf(params IPlaybackTrajectory[] trajs)
        {
            var list = new List<IPlaybackTrajectory>(trajs);
            var members = new List<int>();
            for (int i = 0; i < list.Count; i++) members.Add(i);
            return GhostPlaybackLogic.BuildLoopTurnBackBodies(members, list);
        }

        private static double MismatchDeg(CelestialBody body, double loopUT, double currentUT, double shiftSeconds)
        {
            const double lat = 3.0, lon = 40.0, alt = 38500.0;
            double conicInertialLon = TrajectoryMath.FrameTransform.LiftToInertial(lat, lon, alt, body, loopUT).y;
            double placedLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(lon, shiftSeconds, body);
            double placedInertialLon = TrajectoryMath.FrameTransform.LiftToInertial(lat, placedLon, alt, body, currentUT).y;
            double d = (placedInertialLon - conicInertialLon) % 360.0;
            if (d < 0.0) d += 360.0;
            return Math.Min(d, 360.0 - d);
        }

        // ---- which bodies qualify ----

        [Theory]
        [InlineData(SegmentEnvironment.Atmospheric, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, true)]
        [InlineData(SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(SegmentEnvironment.Approach, true)]
        [InlineData(SegmentEnvironment.ExoPropulsive, false)]
        [InlineData(SegmentEnvironment.ExoBallistic, false)]
        public void SurfaceCoupledEnvironment_MatchesTheSchedulerRotationRule(SegmentEnvironment env, bool expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.IsSurfaceCoupledEnvironment(env));
        }

        [Fact]
        public void OrbitOnlyBody_Qualifies_LaunchBodyDoesNot()
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            Assert.True(bodies.IsOrbitOnly("Minmus"));
            Assert.False(bodies.IsOrbitOnly("Kerbin"));
            Assert.False(bodies.IsOrbitOnly(null));
            Assert.False(bodies.IsOrbitOnly(""));
            // A body the set never visits is orbit-only (nothing ties it to its ground).
            Assert.True(bodies.IsOrbitOnly("Mun"));
        }

        [Fact]
        public void LandingBody_NeverQualifies_SurfaceSection()
        {
            var rec = Ga2LikeRecording();
            rec.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Minmus", 277300, 277400));
            Assert.False(BodiesOf(rec).IsOrbitOnly("Minmus"));
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        [InlineData(TerminalState.Destroyed)]
        public void LandingBody_NeverQualifies_GroundEnding(TerminalState terminal)
        {
            var rec = Ga2LikeRecording();
            rec.TerminalStateValue = terminal;
            Assert.False(BodiesOf(rec).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void GroundEnding_WithoutEndpointBody_FallsBackToSurfacePosAndLastPoint()
        {
            var rec = new Recording { RecordingId = "r", TerminalStateValue = TerminalState.Landed };
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, "Mun", 0, 10));
            rec.Points.Add(Pt(0, "Mun"));
            Assert.False(BodiesOf(rec).IsOrbitOnly("Mun"));

            var rec2 = new Recording
            {
                RecordingId = "r2",
                TerminalStateValue = TerminalState.Landed,
                SurfacePos = new SurfacePosition { body = "Ike" },
            };
            rec2.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, "Ike", 0, 10));
            Assert.False(BodiesOf(rec2).IsOrbitOnly("Ike"));
        }

        [Fact]
        public void AtmospherePass_Disqualifies()
        {
            var rec = Ga2LikeRecording();
            rec.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, "Duna", 300000, 300100));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, "Duna", 300100, 300200));
            Assert.False(BodiesOf(rec).IsOrbitOnly("Duna"));
            Assert.True(BodiesOf(rec).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void ApproachPass_DisqualifiesOnlyWhenTheRecordingEndsFalling()
        {
            // Approach only names a height over a body without air: a pass or an orbit that low is
            // still an orbit, unless the recording comes down from there (todo
            // ROUTE-LOW-STATION-READS-AS-GROUND).
            var rec = Ga2LikeRecording();
            rec.TrackSections.Add(Section(SegmentEnvironment.Approach, "Minmus", 277300, 277350));
            Assert.True(BodiesOf(rec).IsOrbitOnly("Minmus"));
            foreach (TerminalState fell in new[]
                { TerminalState.SubOrbital, TerminalState.Landed, TerminalState.Destroyed })
            {
                rec.TerminalStateValue = fell;
                Assert.False(BodiesOf(rec).IsOrbitOnly("Minmus"));
            }
        }

        [Theory]
        [InlineData("Sub-orbital", false)]
        [InlineData("Landed", false)]
        [InlineData("Orbiting", true)]
        [InlineData("EVA", true)]
        [InlineData(null, true)]
        public void TakeOffFromHighGround_StaysOnItsGround(string startSituation, bool orbitOnly)
        {
            // Off a body without air the surface label ends 100 m over the datum: a ship leaving a plateau is
            // recorded as Approach from its first sample.
            var rec = new Recording { RecordingId = "up", TerminalStateValue = TerminalState.Orbiting, StartSituation = startSituation };
            rec.TrackSections.Add(Section(SegmentEnvironment.Approach, "Mun", 1000, 1200));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, "Mun", 1200, 5000));
            rec.TrackSections.Add(Section(SegmentEnvironment.Approach, "Minmus", 9000, 9100));
            Assert.Equal(orbitOnly, BodiesOf(rec).IsOrbitOnly("Mun"));
            Assert.True(BodiesOf(rec).IsOrbitOnly("Minmus"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APieceCutFromTheSurface_StaysOnItsGround_WhenTheSurfacePieceIsNotLooped(bool takesOff)
        {
            Recording Piece(string id, SegmentEnvironment env, double from, double to)
            {
                var p = new Recording { RecordingId = id, RecordedVesselGuid = "11111111222233334444555555555555",
                    ExplicitStartUT = from, ExplicitEndUT = to };
                p.TrackSections.Add(Section(env, "Mun", from, to));
                return p;
            }
            Recording low = Piece("low", SegmentEnvironment.Approach, 1000, 1200);
            Recording ground = takesOff ? Piece("ground", SegmentEnvironment.SurfaceStationary, 500, 1000)
                : Piece("ground", SegmentEnvironment.SurfaceMobile, 1200, 1300);
            Recording space = takesOff ? Piece("space", SegmentEnvironment.ExoBallistic, 1200, 1300)
                : Piece("space", SegmentEnvironment.ExoBallistic, 500, 1000);
            var all = new List<IPlaybackTrajectory> { low, ground, space };
            Assert.False(GhostPlaybackLogic.BuildLoopTurnBackBodies(new[] { 0, 2 }, all).IsOrbitOnly("Mun"));
            ground.RecordedVesselGuid = "99999999222233334444555555555555";
            Assert.True(GhostPlaybackLogic.BuildLoopTurnBackBodies(new[] { 0, 2 }, all).IsOrbitOnly("Mun"));
        }

        [Fact]
        public void ApproachPass_OfABodyAnotherRecordingLandsOn_StaysOnItsGround()
        {
            var pass = Ga2LikeRecording();
            pass.TrackSections.Add(Section(SegmentEnvironment.Approach, "Minmus", 277300, 277350));
            var lander = new Recording { RecordingId = "lander", TerminalStateValue = TerminalState.Landed };
            lander.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Minmus", 277400, 277500));
            Assert.False(BodiesOf(pass, lander).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void BodyFixedFramesAndCheckpoints_NameTheSectionBody()
        {
            var rec = new Recording { RecordingId = "r", TerminalStateValue = TerminalState.Orbiting };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile,
                referenceFrame = ReferenceFrame.Relative,
                bodyFixedFrames = new List<TrajectoryPoint> { Pt(0, "Mun"), Pt(1, "Mun") },
            });
            rec.TrackSections.Add(CheckpointSection(SegmentEnvironment.Atmospheric, "Eve", 2, 3));
            var bodies = BodiesOf(rec);
            Assert.False(bodies.IsOrbitOnly("Mun"));
            Assert.False(bodies.IsOrbitOnly("Eve"));
        }

        [Fact]
        public void PointsWithoutSections_AreConservative_EveryPointBodyIsCoupled()
        {
            var rec = new Recording { RecordingId = "r", TerminalStateValue = TerminalState.Orbiting };
            rec.Points.Add(Pt(0, "Minmus"));
            rec.Points.Add(Pt(1, "Minmus"));
            Assert.False(BodiesOf(rec).IsOrbitOnly("Minmus"));
        }

        // ---- the replayed set ----

        [Fact]
        public void ReplayedSet_UnitMemberLandingOnTheBody_DisqualifiesItForEveryMember()
        {
            var orbiter = Ga2LikeRecording();
            var lander = new Recording { RecordingId = "lander", TerminalStateValue = TerminalState.Landed, EndpointBodyName = "Minmus" };
            lander.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Minmus", 278000, 278100));
            var other = Ga2LikeRecording();
            other.RecordingId = "unrelated";
            var list = new List<IPlaybackTrajectory> { orbiter, lander, other };
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>
                {
                    { 0, new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, 0, 278100, 1077471.259, 0) },
                },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 } });

            var cache = new LoopTurnBackBodiesCache();
            Assert.False(GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, units).IsOrbitOnly("Minmus"));
            Assert.False(GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 1, list, units).IsOrbitOnly("Minmus"));
            // A standalone loop of the unrelated orbiter reads only itself.
            Assert.True(GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 2, list, units).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void ReplayedSet_LoopSyncedDebris_ResolvesThroughItsParent()
        {
            var parent = Ga2LikeRecording();
            var debris = new Recording
            {
                RecordingId = "debris",
                TerminalStateValue = TerminalState.Destroyed,
                EndpointBodyName = "Minmus",
                LoopSyncParentIdx = 0,
            };
            debris.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, "Minmus", 277100, 277200));
            var list = new List<IPlaybackTrajectory> { parent, debris };

            var set = new List<int>();
            GhostPlaybackLogic.CollectLoopReplayedSet(1, list, null, set, null);
            Assert.Equal(new[] { 0, 1 }, set.ToArray());
            GhostPlaybackLogic.CollectLoopReplayedSet(0, list, null, set, null);
            Assert.Equal(new[] { 0, 1 }, set.ToArray());

            // The debris crashes on Minmus, so the parent's Minmus stretches stay on the ground too.
            var cache = new LoopTurnBackBodiesCache();
            Assert.False(GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, null).IsOrbitOnly("Minmus"));
            Assert.False(GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 1, list, null).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void ReplayedSet_ReaimedWindow_ReadsItsInnerRecording()
        {
            var inner = Ga2LikeRecording();
            inner.TerminalStateValue = TerminalState.Landed;
            var window = new Parsek.Reaim.ReaimedTrajectory(inner, new List<OrbitSegment>());
            Assert.Empty(window.TrackSections);
            Assert.False(BodiesOf(window).IsOrbitOnly("Minmus"));
        }

        [Fact]
        public void Cache_RebuildsWhenAMemberChanges()
        {
            var rec = Ga2LikeRecording();
            var list = new List<IPlaybackTrajectory> { rec };
            var cache = new LoopTurnBackBodiesCache();
            var first = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, null);
            Assert.Same(first, GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, null));
            Assert.True(first.IsOrbitOnly("Minmus"));

            var landed = Ga2LikeRecording();
            landed.TerminalStateValue = TerminalState.Landed;
            list[0] = landed;
            var second = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, null);
            Assert.NotSame(first, second);
            Assert.False(second.IsOrbitOnly("Minmus"));
        }

        // ---- the shift, and its composition with the phasing knob ----

        [Fact]
        public void OffsetZero_IsIdentity_KnobShiftUnchanged()
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            Assert.Equal(0.0, LoopTurnBack.ResolveShiftSeconds("Minmus", 0.0, 0.0, bodies));
            Assert.Equal(-120.0, LoopTurnBack.ResolveShiftSeconds("Minmus", -120.0, 0.0, bodies));
            Assert.Equal(-120.0, LoopTurnBack.ResolveShiftSeconds("Minmus", -120.0, 1e-6, bodies));
            Assert.Equal(-120.0, LoopTurnBack.ResolveShiftSeconds("Minmus", -120.0, double.NaN, bodies));
            // Outside a loop there is no set: every body keeps the knob shift whatever the offset.
            Assert.Equal(-120.0, LoopTurnBack.ResolveShiftSeconds("Minmus", -120.0, LoopOffsetSeconds, null));
            Assert.False(default(LoopTurnBack).IsActive);
            Assert.Equal(7.0, default(LoopTurnBack).ShiftFor("Minmus", 7.0));
        }

        [Fact]
        public void LandingBody_KeepsTheKnobShift()
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            Assert.Equal(-120.0, LoopTurnBack.ResolveShiftSeconds("Kerbin", -120.0, LoopOffsetSeconds, bodies));
            Assert.Equal(0.0, LoopTurnBack.ResolveShiftSeconds("Kerbin", 0.0, LoopOffsetSeconds, bodies));
        }

        [Fact]
        public void TurnBackStruct_ShiftsOnlyOrbitOnlyBodies()
        {
            var turnBack = new LoopTurnBack(LoopOffsetSeconds, BodiesOf(Ga2LikeRecording()));
            Assert.True(turnBack.IsActive);
            Assert.Equal(LoopOffsetSeconds, turnBack.ShiftFor("Minmus", -50.0));
            Assert.Equal(-50.0, turnBack.ShiftFor("Kerbin", -50.0));
            Assert.Equal(LoopOffsetSeconds, turnBack.BodyFixedShiftFor("Minmus"));
            Assert.Equal(0.0, turnBack.BodyFixedShiftFor("Kerbin"));
        }

        [Fact]
        public void PlacementBegin_WritesTheOffsetOnlyForAStampedLoopState()
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            var state = new GhostPlaybackState();
            // Not stamped (a non-loop ghost): offset 0, nothing turned.
            var none = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, RecordedWarpOutUT);
            Assert.False(none.IsActive);
            Assert.Equal(0.0, state.loopReplayOffsetSeconds);

            GhostPlaybackLogic.StampLoopTurnBack(state, bodies, RecordedWarpOutUT + LoopOffsetSeconds);
            var tb = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, RecordedWarpOutUT);
            Assert.True(tb.IsActive);
            Assert.Equal(LoopOffsetSeconds, state.loopReplayOffsetSeconds, 6);
            Assert.Equal(LoopOffsetSeconds, GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, "Minmus").Seconds, 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, "Kerbin"));

            // The next frame drives it as a non-loop ghost: the stamp clears the offset.
            GhostPlaybackLogic.StampLoopTurnBack(state, null, RecordedWarpOutUT + LoopOffsetSeconds);
            Assert.Equal(0.0, state.loopReplayOffsetSeconds);
            Assert.False(GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, RecordedWarpOutUT).IsActive);
        }

        [Fact]
        public void KnobComposition_TheTurnBackReplacesTheKnobShift_NoDoubleCount()
        {
            // A knob loop: launch 600 s later than the span clock's rotation-aligned instant
            // (an extension of 600 s). knob = (now - launch) - (loopUT - spanStart).
            double spanStartUT = 100.0;
            double launchUT = spanStartUT + LoopOffsetSeconds;
            double loopUT = RecordedWarpOutUT;
            double knob = 600.0;
            double currentUT = launchUT + (loopUT - spanStartUT) + knob;
            Assert.Equal(knob, GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                currentUT, launchUT, loopUT, spanStartUT), 6);

            double offset = currentUT - loopUT;
            Assert.Equal(knob + (launchUT - spanStartUT), offset, 6);

            var bodies = BodiesOf(Ga2LikeRecording());
            double minmusShift = LoopTurnBack.ResolveShiftSeconds("Minmus", knob, offset, bodies);
            Assert.Equal(offset, minmusShift, 6);

            // The resolved shift lands Minmus's body-fixed point on its conic; knob + offset would not.
            CelestialBody minmus = FakeBody();
            Assert.True(MismatchDeg(minmus, loopUT, currentUT, minmusShift) < 1e-6);
            Assert.True(MismatchDeg(minmus, loopUT, currentUT, knob + offset) > 1.0);

            // Kerbin keeps the knob shift alone (today's behaviour, pad alignment unchanged).
            Assert.Equal(knob, LoopTurnBack.ResolveShiftSeconds("Kerbin", knob, offset, bodies), 6);
        }

        // ---- GA-2 arithmetic ----

        [Fact]
        public void GA2Cycle1_TheCaptureBurnJoinsItsConic()
        {
            CelestialBody minmus = FakeBody();
            var bodies = BodiesOf(Ga2LikeRecording());
            double currentUT = RecordedWarpOutUT + LoopOffsetSeconds;
            double knob = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                currentUT, RelaunchUT, RecordedWarpOutUT, RelaunchUT - LoopOffsetSeconds);
            Assert.Equal(0.0, knob, 6);

            // Without the turn-back (knob only) the gap is 241.2 deg, about 170 km.
            double before = MismatchDeg(minmus, RecordedWarpOutUT, currentUT, knob);
            Assert.InRange(360.0 - before, 241.1, 241.3);

            double shift = LoopTurnBack.ResolveShiftSeconds(
                "Minmus", knob, currentUT - RecordedWarpOutUT, bodies);
            double after = MismatchDeg(minmus, RecordedWarpOutUT, currentUT, shift);
            double chordMeters = 2.0 * WarpOutRadiusMeters * Math.Sin(after * Math.PI / 360.0);
            Assert.True(after < 1e-6, "residual " + after + " deg");
            Assert.True(chordMeters < 0.01, "residual " + chordMeters + " m");
            Assert.InRange(GhostPlaybackLogic.LoopTurnBackDegrees(shift, MinmusSiderealSeconds), 241.1, 241.3);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void GA2EveryCycle_TheGapClosesOnMinmus_AndKerbinStaysAligned(int cycle)
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            double offset = cycle * LoopOffsetSeconds;
            double currentUT = RecordedWarpOutUT + offset;

            CelestialBody minmus = FakeBody();
            double minmusShift = LoopTurnBack.ResolveShiftSeconds("Minmus", 0.0, offset, bodies);
            Assert.True(MismatchDeg(minmus, RecordedWarpOutUT, currentUT, minmusShift) < 1e-6);

            rotationPeriodSeconds = KerbinSiderealSeconds;
            CelestialBody kerbin = FakeBody();
            double kerbinShift = LoopTurnBack.ResolveShiftSeconds("Kerbin", 0.0, offset, bodies);
            Assert.Equal(0.0, kerbinShift);
            Assert.True(MismatchDeg(kerbin, RecordedWarpOutUT, currentUT, kerbinShift) < 0.001);
        }

        // ---- the log line ----

        [Fact]
        public void TurnBackLog_NamesRecordingBodyShiftAndDegrees_RateLimited()
        {
            var bodies = BodiesOf(Ga2LikeRecording());
            GhostPlaybackLogic.LogLoopTurnBackApplied(bodies, "flight", "ga2-kerbalx", "Minmus",
                LoopOffsetSeconds, GhostPlaybackLogic.LoopTurnBackDegrees(LoopOffsetSeconds, MinmusSiderealSeconds));
            GhostPlaybackLogic.LogLoopTurnBackApplied(bodies, "flight", "ga2-kerbalx", "Minmus",
                LoopOffsetSeconds, 241.2);
            int count = 0;
            foreach (string l in logLines)
            {
                if (l.Contains("[Playback]") && l.Contains("Loop turn-back: rec=ga2-kerbalx body=Minmus surface=flight")
                    && l.Contains("shiftSeconds=1077471.3") && l.Contains("deg=241.2"))
                    count++;
            }
            Assert.Equal(1, count);
            GhostPlaybackLogic.LogLoopTurnBackApplied(null, "flight", "x", "Minmus", 1.0, 1.0);
            Assert.DoesNotContain(logLines, l => l.Contains("rec=x "));
        }
    }
}
