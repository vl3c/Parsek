using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOOP-BODY-FIXED-PHASE-MISMATCH (FIXED 2026-12-08). The placement arithmetic below is
    /// unchanged and still true; the fix is in the loop's TIMING, never its placement.
    ///
    /// A looped replay hands the positioner the recorded UT (the loop UT). Two placements of
    /// one recording disagree unless the body has turned whole days over the replay offset:
    /// - an orbit segment or an OrbitalCheckpoint section is placed by
    ///   <c>orbit.getPositionAtUT(loopUT)</c> (ParsekFlightGhostPositioner.Orbit.cs
    ///   PositionGhostFromOrbit, reached from .Checkpoint.cs and .Loop.cs PositionLoopGhost):
    ///   the conic sits where it was in space at the recorded instant;
    /// - an Absolute body-fixed point is placed by
    ///   <c>body.GetWorldSurfacePosition(lat, ShiftLongitudeDegrees(lon, shift), alt)</c>
    ///   (ParsekFlightGhostPositioner.Points.cs) against the body's CURRENT rotation, and the
    ///   shift is 0 for a loop with no phasing knob
    ///   (GhostPlaybackEngine.LoopUnits.cs step 5c, GhostPlaybackLogic.SpanClock.cs
    ///   ComputeScheduledBodyFixedShiftSeconds);
    /// - the R4b planet turn that would carry a conic into the body-fixed frame applies only
    ///   to a ground-ending predicted tail (GhostPlaybackLogic.ResolveTailPlanetTurnSeconds).
    ///
    /// So the body-fixed stretch is turned against the conic by the body's rotation over the
    /// replay offset (currentUT - loopUT). Before the fix an off-rails (Absolute) Exo section
    /// was not a body-fixed segment for the rotation hand-off, so an orbit-only Minmus arrival
    /// locked no Minmus rotation and GA-2's first window sat 241 deg off. The fix
    /// (MissionPeriodicity.ExtractConstraints rule 2) counts it, so Rotation(Minmus) joins the
    /// schedule and the loop relaunches only where Minmus has turned (close to) whole days:
    /// GA-2's first window is now the old cycle 3, 3.7 deg off, inside the Loose band.
    /// </summary>
    [Collection("Sequential")]
    public class LoopBodyFixedPhaseCharacterizationTests : IDisposable
    {
        // GA-2's host (minmus-orbit-recorded, V7M's loop): loop UT = recorded UT + offset.
        private const double LoopOffsetSeconds = 1077471.259;
        private const double RelaunchUT = 1077505.699;
        private const double RecordedWarpOutUT = 277001.1;
        private const double MinmusSiderealSeconds = 40400.0;
        private const double KerbinSiderealSeconds = 21549.425;
        // Radius of the warp-out frame from Minmus's centre (60 km body + about 38.5 km).
        private const double WarpOutRadiusMeters = 98500.0;

        private double rotationPeriodSeconds = MinmusSiderealSeconds;

        public LoopBodyFixedPhaseCharacterizationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => rotationPeriodSeconds;
        }

        public void Dispose()
        {
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static CelestialBody FakeBody()
        {
            // FrameTransform reads the period through the test hook; any non-null instance works.
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        /// <summary>
        /// Angle (degrees, [0, 360)) by which a recorded body-fixed point, placed the way the
        /// loop places it today, sits east of the conic it was recorded on. The conic replayed
        /// at the loop UT is at the point's inertial longitude at the recorded instant; the
        /// point is resolved against the body's rotation at the current UT.
        /// </summary>
        private static double MismatchDeg(CelestialBody body, double loopUT, double currentUT,
            double bodyFixedShiftSeconds)
        {
            const double lat = 3.0, lon = 40.0, alt = 38500.0;
            double conicInertialLon = TrajectoryMath.FrameTransform
                .LiftToInertial(lat, lon, alt, body, loopUT).y;
            double placedLon = TrajectoryMath.FrameTransform
                .ShiftLongitudeDegrees(lon, bodyFixedShiftSeconds, body);
            double placedInertialLon = TrajectoryMath.FrameTransform
                .LiftToInertial(lat, placedLon, alt, body, currentUT).y;
            double d = (placedInertialLon - conicInertialLon) % 360.0;
            if (d < 0.0) d += 360.0;
            return d;
        }

        [Fact]
        public void KnobLessLoop_BodyFixedShiftIsZero_DespiteTheReplayOffset()
        {
            // A knob-less span clock has loopUT = spanStart + (currentUT - launchUT), so the
            // derotation the positioner applies to body-fixed points is exactly 0 however far
            // the cycle is from the recording.
            double spanStartUT = RelaunchUT - LoopOffsetSeconds;
            double currentUT = RecordedWarpOutUT + LoopOffsetSeconds;
            double shift = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                currentUT, RelaunchUT, RecordedWarpOutUT, spanStartUT);
            Assert.Equal(0.0, shift, 6);
            Assert.Equal(LoopOffsetSeconds, currentUT - RecordedWarpOutUT, 6);
        }

        [Fact]
        public void LoopReplay_RecordedOrbitSegment_IsNotTurnedWithThePlanet()
        {
            // GA-2's on-rails approach is a recorded (not predicted) Minmus conic inside the
            // recording; R4b's planet turn covers only a ground-ending predicted tail, so the
            // conic stays where it was in space at the recorded UT.
            var rec = new Recording
            {
                RecordingId = "ga2-like",
                VesselName = "Kerbal X",
                TerminalStateValue = TerminalState.Orbiting,
            };
            var seg = new OrbitSegment
            {
                startUT = 276411.3,
                endUT = RecordedWarpOutUT,
                bodyName = "Minmus",
                semiMajorAxis = 120000.0,
                eccentricity = 0.4,
                isPredicted = false,
            };
            rec.OrbitSegments.Add(seg);
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                rec, seg, isReplay: true,
                playbackUT: RecordedWarpOutUT,
                currentUT: RecordedWarpOutUT + LoopOffsetSeconds));
        }

        [Fact]
        public void GA2Cycle1_BodyFixedFramesSit241DegFromTheConic_About170KmAtTheWarpOut()
        {
            CelestialBody minmus = FakeBody();
            double mismatch = MismatchDeg(minmus, RecordedWarpOutUT,
                RecordedWarpOutUT + LoopOffsetSeconds, bodyFixedShiftSeconds: 0.0);
            // Today's behaviour (the defect): Minmus's extra turn over the offset.
            Assert.InRange(mismatch, 241.1, 241.3);
            double chordMeters = 2.0 * WarpOutRadiusMeters
                * Math.Sin(mismatch * Math.PI / 360.0);
            Assert.InRange(chordMeters, 169000.0, 170000.0);
        }

        [Theory]
        [InlineData(1, 241.2)]
        [InlineData(2, 122.5)]
        [InlineData(3, 3.7)]
        [InlineData(4, 244.9)]
        public void GA2ByCycle_MismatchIsMinmusTurnOverTheOffset(int cycle, double expectedDeg)
        {
            CelestialBody minmus = FakeBody();
            double offset = cycle * LoopOffsetSeconds;
            double mismatch = MismatchDeg(minmus, RecordedWarpOutUT,
                RecordedWarpOutUT + offset, bodyFixedShiftSeconds: 0.0);
            Assert.InRange(mismatch, expectedDeg - 0.1, expectedDeg + 0.1);
        }

        // The fixed schedule (todo LOOP-BODY-FIXED-PHASE-MISMATCH): the builder over GA-2's
        // fixture now picks 3232448.217, the old cycle-3 relaunch (MissionPeriodicityTests
        // Build_Ga2LikeMinmusLoop_RelaunchesOnlyWhereMinmusHasTurnedWhole pins the schedule).
        private const double FixedRelaunchUT = 3232448.217;
        private const double Ga2Ut0 = 34.44;
        private const double LooseBandDegrees = 5.0;

        [Fact]
        public void FixedSchedule_FirstWindowIsTheOldCycle3()
        {
            Assert.Equal(3.0 * LoopOffsetSeconds, FixedRelaunchUT - Ga2Ut0, 3);
        }

        [Fact]
        public void FixedSchedule_WarpOutSitsOnTheConicWithinTheLooseBand()
        {
            CelestialBody minmus = FakeBody();
            double offset = FixedRelaunchUT - Ga2Ut0;
            double mismatch = MismatchDeg(minmus, RecordedWarpOutUT,
                RecordedWarpOutUT + offset, bodyFixedShiftSeconds: 0.0);
            double fromZero = Math.Min(mismatch, 360.0 - mismatch);
            Assert.True(fromZero < LooseBandDegrees, "Minmus mismatch " + fromZero + " deg");
            Assert.InRange(fromZero, 3.6, 3.8);
            // The remaining gap at the warp-out radius (about 6.4 km): the lane's attitude seam
            // still reads it as a teleport above its 1000 m bound, so a no-teleport gate needs a
            // band under about 0.58 deg there.
            double chordMeters = 2.0 * WarpOutRadiusMeters
                * Math.Sin(fromZero * Math.PI / 360.0);
            Assert.InRange(chordMeters, 6200.0, 6500.0);
        }

        [Fact]
        public void FixedSchedule_MinmusRotationIsLockedFromTheOffRailsSections()
        {
            // The constraint the fix adds, from a GA-2-shaped tree: a Kerbin pad ascent, a Kerbin
            // orbit, an off-rails Minmus line-up, an on-rails Minmus checkpoint, and the 1x
            // warp-out with the capture burn.
            var ex = MissionPeriodicityTests.Extract(MissionPeriodicityTests.Ga2LikeTree(),
                MissionPeriodicityTests.StockFake());
            Assert.Contains(ex.Constraints, c => c.Kind == ConstraintKind.Rotation
                && c.BodyName == "Minmus" && c.FromExoBodyFixed
                && c.PeriodSeconds == MinmusSiderealSeconds);
        }

        [Fact]
        public void PadAlignedLaunchBody_ShowsNoMismatch_TheOffsetIsWholeKerbinDays()
        {
            // The loop is pad-aligned: the offset is 50 Kerbin sidereal days, so Kerbin's
            // body-fixed stretches and its conics agree; only another body shows the turn.
            rotationPeriodSeconds = KerbinSiderealSeconds;
            CelestialBody kerbin = FakeBody();
            double mismatch = MismatchDeg(kerbin, RecordedWarpOutUT,
                RecordedWarpOutUT + LoopOffsetSeconds, bodyFixedShiftSeconds: 0.0);
            double fromZero = Math.Min(mismatch, 360.0 - mismatch);
            Assert.True(fromZero < 0.001, "Kerbin mismatch " + fromZero + " deg");
        }

        [Fact]
        public void ADerotationByTheWholeReplayOffset_WouldCloseIt()
        {
            // Not wired anywhere today: the knob's own derotation, fed the whole replay offset
            // instead of its knob-only residue, lands the body-fixed frame on the conic. Pins the
            // arithmetic of fix option A in the todo (and shows the sign the knob uses).
            CelestialBody minmus = FakeBody();
            double mismatch = MismatchDeg(minmus, RecordedWarpOutUT,
                RecordedWarpOutUT + LoopOffsetSeconds, bodyFixedShiftSeconds: LoopOffsetSeconds);
            double fromZero = Math.Min(mismatch, 360.0 - mismatch);
            Assert.True(fromZero < 1e-6, "residual " + fromZero + " deg");
        }
    }
}
