using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOOP-BODY-FIXED-PHASE-MISMATCH, GA-2's re-flight 2026-12-09_0833: the loop turn-back
    /// must turn a body-fixed ATTITUDE the same way it turns the body-fixed position. The
    /// position is shifted by <c>ShiftLongitudeDegrees</c> (lon - angle); in the body-local frame
    /// stock's <c>GetRelSurfaceNVector</c> defines (lon 0 on +x, lon 90 on +z, north +y) that is
    /// <c>AngleAxis(+angle, up)</c>, so the surface-relative rotation must take the same turn.
    /// The flight showed <c>Attitude pre-turn: ... jumpDeg=127.0</c>: the target took the
    /// opposite turn, 2 x 241.2 deg away from the conic's attitude (482.4 - 360 = 122.4, plus
    /// the 4.5 deg frame-consistent residue).
    /// </summary>
    [Collection("Sequential")]
    public class LoopTurnBackAttitudeTests : IDisposable
    {
        // Lane GA-2's host (minmus-orbit-recorded, V7M's loop, cycle 1).
        private const double LoopOffsetSeconds = 1077471.259;
        private const double RecordedWarpOutUT = 277001.1;
        private const double MinmusSiderealSeconds = 40400.0;
        private const float FrameConsistentResidueDeg = 4.5f;

        private readonly List<string> logLines = new List<string>();
        private double logClock;

        public LoopTurnBackAttitudeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => MinmusSiderealSeconds;
        }

        public void Dispose()
        {
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static CelestialBody FakeBody()
        {
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        // Stock GetRelSurfaceNVector: SphericalVector(lat, lon).xzy.
        private static Vector3 Rel(double latDeg, double lonDeg)
        {
            double lat = latDeg * Math.PI / 180.0, lon = lonDeg * Math.PI / 180.0;
            return new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat),
                (float)(Math.Cos(lat) * Math.Sin(lon)));
        }

        // The body's rotation at UT t in an inertial world whose axes match the body-local frame
        // at phase 0: a body-fixed point at lon sits at inertial lon + phase(t) (LiftToInertial),
        // and AngleAxis(theta, up) maps lon to lon - theta.
        private static Quaternion BodyRotationAt(double ut)
        {
            double phase = TrajectoryMath.FrameTransform.RotationAngleAtUT(FakeBody(), ut) % 360.0;
            return TrajectoryMath.PureAngleAxis((float)(-phase), Vector3.up);
        }

        private static float AngleBetween(Vector3 a, Vector3 b)
            => Vector3.Angle(a, b);

        // A recorded surface-relative attitude, rolled and pitched off every axis.
        private static readonly Quaternion RecordedSrfRel = TrajectoryMath.PureMultiply(
            TrajectoryMath.PureAngleAxis(37f, new Vector3(0.3f, 0.2f, 0.9f)),
            TrajectoryMath.PureAngleAxis(-64f, Vector3.right));

        [Theory]
        [InlineData(0.0, 0.0, 1000.0)]
        [InlineData(12.0, 40.0, LoopOffsetSeconds)]
        [InlineData(-33.0, 170.0, 25000.0)]
        [InlineData(5.0, -120.0, -9000.0)]
        public void ShiftedAttitude_TurnsLikeTheShiftedLongitude(double lat, double lon, double shiftSeconds)
        {
            CelestialBody body = FakeBody();
            Quaternion shifted = TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(
                RecordedSrfRel, shiftSeconds, body);
            // The rigid turn the attitude took, applied to the recorded body-local position.
            Quaternion turn = TrajectoryMath.PureMultiply(shifted, TrajectoryMath.PureInverse(RecordedSrfRel));
            Vector3 turnedPosition = TrajectoryMath.PureRotateVector(turn, Rel(lat, lon));
            double shiftedLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(lon, shiftSeconds, body);
            Assert.True(AngleBetween(turnedPosition, Rel(lat, shiftedLon)) < 0.05f,
                "the attitude turned " + AngleBetween(turnedPosition, Rel(lat, shiftedLon)).ToString("F2", CultureInfo.InvariantCulture)
                + " deg away from the turned position");
        }

        [Fact]
        public void ShiftedAttitude_MatchesTheSpaceCenterRigidTurn()
        {
            // The Space Center and the anchor poses turn through TailPlanetTurn, built from the
            // body's own surface positions; the flight positioner shifts the surface attitude.
            // The two must be one turn.
            CelestialBody body = FakeBody();
            Quaternion bodyRot = BodyRotationAt(RecordedWarpOutUT + LoopOffsetSeconds);
            Vector3d pole = (Vector3d)TrajectoryMath.PureRotateVector(bodyRot, Rel(90.0, 0.0));
            Vector3d equator = (Vector3d)TrajectoryMath.PureRotateVector(bodyRot, Rel(0.0, 0.0));
            Vector3d turned = (Vector3d)TrajectoryMath.PureRotateVector(bodyRot,
                Rel(0.0, TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, LoopOffsetSeconds, body)));
            Assert.True(GhostPlaybackLogic.TryBuildTailPlanetTurn(pole, equator, turned,
                out GhostPlaybackLogic.TailPlanetTurn planetTurn));

            Quaternion viaPlanetTurn = planetTurn.ApplyRotation(TrajectoryMath.PureMultiply(bodyRot, RecordedSrfRel));
            Quaternion viaShift = TrajectoryMath.PureMultiply(bodyRot,
                TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(RecordedSrfRel, LoopOffsetSeconds, body));
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(viaPlanetTurn, viaShift) < 0.05f,
                "flight and Space Center turns differ by "
                + TrajectoryMath.ComputeQuaternionAngleDegrees(viaPlanetTurn, viaShift).ToString("F2", CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Ga2_TurnedRecordedAttitude_IsTheAttitudeAtTheRecordedInstant()
        {
            // A turned Absolute frame shows bodyRotation(live) * shifted srfRel; it must be the
            // attitude the vessel had in space at the recorded instant, which the conic replays.
            double liveUT = RecordedWarpOutUT + LoopOffsetSeconds;
            Quaternion recordedWorld = TrajectoryMath.PureMultiply(BodyRotationAt(RecordedWarpOutUT), RecordedSrfRel);
            Quaternion drawn = TrajectoryMath.PureMultiply(BodyRotationAt(liveUT),
                TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(RecordedSrfRel, LoopOffsetSeconds, FakeBody()));
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(recordedWorld, drawn) < 0.1f,
                "turned frame attitude off by "
                + TrajectoryMath.ComputeQuaternionAngleDegrees(recordedWorld, drawn).ToString("F1", CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Ga2_PreTurnJump_IsTheFrameConsistentResidue()
        {
            // GA-2 cycle 1: the coast run ends at the warp-out frame F0 (277001.1); the aligned
            // attitude off the conic is the recorded attitude at F0 up to the 4.5 deg residue the
            // offline check read; the pre-turn target is F0's surface attitude turned back by
            // the replay offset (ParsekFlightGhostPositioner.ResolvePreTurnTargetBodyFixed) and
            // held to Minmus as it stands (GhostAttitudeSeams.ApplyPreTurn). The lane gates the
            // logged jumpDeg under 30.
            double liveAtEnd = RecordedWarpOutUT + LoopOffsetSeconds;
            Quaternion recordedWorld = TrajectoryMath.PureMultiply(BodyRotationAt(RecordedWarpOutUT), RecordedSrfRel);
            Quaternion aligned = TrajectoryMath.PureMultiply(
                TrajectoryMath.PureAngleAxis(FrameConsistentResidueDeg, new Vector3(0.6f, -0.2f, 0.77f)), recordedWorld);
            Quaternion targetBodyFixed = TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(
                TrajectoryMath.SanitizeQuaternion(RecordedSrfRel), LoopOffsetSeconds, FakeBody());
            var coast = new GhostCoastPlacement
            {
                Run = new GhostCoastRun
                {
                    Valid = true,
                    StartUT = 276411.3,
                    EndUT = RecordedWarpOutUT,
                    Lead = 1,
                    Source = GhostCoastLeadSource.NextRecorded,
                    Cos = 0.99,
                    HasPreTurn = true,
                    PreTurnBodyName = "Minmus",
                    PreTurnUT = RecordedWarpOutUT,
                    PreTurnSurfaceRelative = RecordedSrfRel,
                },
                SegmentStartUT = 276411.3,
                PreTurnTargetBodyFixed = targetBodyFixed,
            };

            var seams = new GhostAttitudeSeams();
            float rt = 0f;
            Quaternion last = aligned;
            for (int i = 0; i < 40; i++)
            {
                double drawnUT = RecordedWarpOutUT - 3.5 + i * 0.1;
                if (drawnUT > RecordedWarpOutUT)
                    break;
                logClock = rt;
                seams.BeginFrame(7, rt);
                last = seams.Resolve(new GhostAttitudeFrame
                {
                    GhostId = 7,
                    RecordingId = "73885dfe2a22466384456557b763731a",
                    Aligned = true,
                    Target = aligned,
                    BodyRotation = BodyRotationAt(drawnUT + LoopOffsetSeconds),
                    BodyName = "Minmus",
                    BodyRelativePosition = new Vector3d(98500.0, 0.0, 0.0),
                    PlaybackUT = drawnUT,
                    RealTime = rt,
                    FrameCount = i,
                    Watched = true,
                    Coast = coast,
                    WarpRate = 1f,
                });
                rt += 0.1f;
            }

            string line = logLines.Single(l => l.Contains("Attitude pre-turn: rec="));
            Match m = Regex.Match(line, @"jumpDeg=([0-9.]+)");
            Assert.True(m.Success, line);
            double jump = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(jump < 30.0, "GA-2's pre-turn gate (< 30) reads " + line);
            Assert.InRange(jump, FrameConsistentResidueDeg - 0.3, FrameConsistentResidueDeg + 0.3);

            // The pre-turn ends on the attitude the turned warp-out frame shows.
            Quaternion recordedFrameDrawn = TrajectoryMath.PureMultiply(BodyRotationAt(liveAtEnd), targetBodyFixed);
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(last, recordedFrameDrawn) < 0.5f);
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(last, recordedWorld) < 0.5f);
        }
    }
}
