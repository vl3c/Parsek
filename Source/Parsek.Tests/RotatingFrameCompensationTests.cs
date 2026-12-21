using System;
using System.Globalization;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// TRACER-ROTATING-FRAME-FALSE-TELEPORT: the render tracers' motion checks take the turn of
    /// KSP's rotating world frame out of a frame-to-frame step. The sign cells model stock's own
    /// conventions independently of the helper (decompiled KSP 1.12.5:
    /// <c>angularVelocity = Vector3d.down * 2 pi / rotationPeriod</c>, a body-fixed point moves at
    /// <c>getRFrmVel = Cross(angularVelocity, r)</c>, and <c>GetSrfVelocity = v_inertial -
    /// getRFrmVel</c>, so in the rotating world an inertial point moves at
    /// <c>-Cross(angularVelocity, r)</c>) and are fed lane V3L's logged numbers (run
    /// 2026-12-21_0952).
    /// </summary>
    public class RotatingFrameCompensationTests
    {
        // Kerbin's sidereal rotation period and Kerbol's gravitational parameter (stock).
        private const double KerbinRotationPeriod = 21549.425;
        private const double SunGravParameter = 1.1723328e18;

        // The verbatim V3L icon-teleport line:
        // TELEPORT dPos=7781572771m = 324x expected(23992969m) | fromOrbit=[Sun|11589976454|0.1745]
        // ... body=Sun ... warpRate=100000 dt=0.0167 bodyRelPos=(4526308938.90,46310017.25,12785478527.33)
        private const double LoggedDPos = 7781572771.0;
        private const double LoggedExpected = 23992969.0;
        private const double LoggedSma = 11589976454.0;
        private const double LoggedEcc = 0.1745;
        private static readonly Vector3d LoggedBodyRelPos =
            new Vector3d(4526308938.90, 46310017.25, 12785478527.33);

        private static Vector3d KerbinAngularVelocity =>
            new Vector3d(0.0, -1.0, 0.0) * (2.0 * Math.PI / KerbinRotationPeriod);

        // Integrates dr/dt = Cross(omega, r) for dt seconds (Rodrigues, stock component cross
        // product), independent of the helper under test.
        private static Vector3d IntegrateCross(Vector3d r, Vector3d omega, double dt)
        {
            double w = omega.magnitude;
            if (w == 0.0 || dt == 0.0)
                return r;
            Vector3d k = omega / w;
            double theta = w * dt;
            double c = Math.Cos(theta), s = Math.Sin(theta);
            Vector3d kxr = new Vector3d(k.y * r.z - k.z * r.y, k.z * r.x - k.x * r.z, k.x * r.y - k.y * r.x);
            double kd = k.x * r.x + k.y * r.y + k.z * r.z;
            return r * c + kxr * s + k * (kd * (1.0 - c));
        }

        private static RotatingFrameSample Rotating(double inverseRotAngleDeg, Vector3d centre = default(Vector3d))
        {
            return new RotatingFrameSample
            {
                Rotating = true,
                MainBodyName = "Kerbin",
                InverseRotAngleDeg = inverseRotAngleDeg,
                MainBodyPosition = centre,
            };
        }

        private static double V3LDeltaUT()
        {
            double vp = MapRenderTrace.ComputeMaxOrbitalSpeedMeters(LoggedSma, LoggedEcc, SunGravParameter, 0.0);
            return LoggedExpected / vp;
        }

        // The previous body-relative position the probe must have logged one step before the V3L
        // line, built from the current one: back along the prograde heliocentric orbit (inertial),
        // then back through the frame drift. frameDriftSign +1 = stock's -Cross(angularVelocity, r).
        private static Vector3d V3LPreviousLogged(double dt, int frameDriftSign)
        {
            Vector3d cur = LoggedBodyRelPos;
            double r = cur.magnitude;
            double h = Math.Sqrt(SunGravParameter * LoggedSma * (1.0 - LoggedEcc * LoggedEcc));
            double orbitRate = h / (r * r);
            Vector3d spinHat = KerbinAngularVelocity / KerbinAngularVelocity.magnitude;
            // Prograde: the same sense as Kerbin's surface, v = Cross(spinHat * rate, r).
            Vector3d inertialPrevNow = IntegrateCross(cur, spinHat * orbitRate, -dt);
            Vector3d drift = KerbinAngularVelocity * (-frameDriftSign);
            return IntegrateCross(inertialPrevNow, drift, -dt);
        }

        [Fact]
        public void V3LLine_StockFrameDriftReproducesLoggedDPos_OppositeDoesNot()
        {
            double dt = V3LDeltaUT();
            Assert.InRange(dt, 1999.0, 2001.0);
            double withStock = (LoggedBodyRelPos - V3LPreviousLogged(dt, +1)).magnitude;
            double withOpposite = (LoggedBodyRelPos - V3LPreviousLogged(dt, -1)).magnitude;
            // The stock convention reproduces the logged step to 1e-4; the opposite sense is 0.4% off.
            Assert.InRange(Math.Abs(withStock / LoggedDPos - 1.0), 0.0, 1e-4);
            Assert.True(Math.Abs(withOpposite / LoggedDPos - 1.0) > 3e-3,
                "opposite drift ratio " + (withOpposite / LoggedDPos).ToString("R", CultureInfo.InvariantCulture));
        }

        [Fact]
        public void V3LLine_CompensatedStepIsTheOrbitalStep_UnderExpected()
        {
            double dt = V3LDeltaUT();
            Vector3d prev = V3LPreviousLogged(dt, +1);
            double turnDeg = 360.0 * dt / KerbinRotationPeriod;
            // InverseRotAngle wraps through 360 between the samples.
            var prevFrame = Rotating(350.0);
            var curFrame = Rotating((350.0 + turnDeg) % 360.0);
            Assert.Equal(RotatingFrameCompensation.PairKind.Rotating,
                RotatingFrameCompensation.ClassifyPair(prevFrame, curFrame));
            double frameTurn = RotatingFrameCompensation.FrameTurnDegrees(prevFrame, curFrame);
            Assert.InRange(frameTurn - turnDeg, -1e-9, 1e-9);

            double step = RotatingFrameCompensation.InertialStepMeters(prev, LoggedBodyRelPos, frameTurn);
            // The residual is the real orbital step (r * rate * dt, about 1.69e7 m), under the
            // probe's expected bound, where the raw step was 324x over it.
            Assert.InRange(step, 1.5e7, 1.9e7);
            Assert.True(step < LoggedExpected);
            Assert.False(MapRenderTrace.IsIconJump(
                dPos: step, expectedMotionMeters: LoggedExpected, currentFrame: 100,
                floatingOriginShiftFrame: int.MinValue, justReset: false, bodyChanged: false,
                suppressionLifted: false));
            Assert.True(MapRenderTrace.IsIconJump(
                dPos: (LoggedBodyRelPos - prev).magnitude, expectedMotionMeters: LoggedExpected,
                currentFrame: 100, floatingOriginShiftFrame: int.MinValue, justReset: false,
                bodyChanged: false, suppressionLifted: false));
            // The wrong turn sense leaves a step twice the chord.
            Assert.True(RotatingFrameCompensation.InertialStepMeters(prev, LoggedBodyRelPos, -frameTurn) > 1e10);
        }

        [Fact]
        public void ParkedInertialPoint_LoggedAsPureRotation_CompensatesToZero()
        {
            // A hidden parked proto at a fixed inertial point (V3L: 8.978e10 m out): its logged
            // positions are pure rotations of one vector.
            Vector3d inertialNow = new Vector3d(-6.1e10, 3.0e8, 6.58e10);
            double dt = 2000.0;
            Vector3d prevLogged = IntegrateCross(inertialNow, -KerbinAngularVelocity, -dt);
            double turnDeg = 360.0 * dt / KerbinRotationPeriod;
            double raw = (inertialNow - prevLogged).magnitude;
            Assert.True(raw > 4e10);
            double step = RotatingFrameCompensation.InertialStepMeters(prevLogged, inertialNow, turnDeg);
            Assert.InRange(step, 0.0, 1.0);
            Assert.True(RotatingFrameCompensation.InertialStepMeters(prevLogged, inertialNow, -turnDeg) > raw);
        }

        [Fact]
        public void NotRotatingPair_IsByteIdenticalToTheRawDifference()
        {
            var a = default(RotatingFrameSample);
            var b = new RotatingFrameSample { MainBodyName = "Kerbin", InverseRotAngleDeg = 12.5 };
            Assert.Equal(RotatingFrameCompensation.PairKind.NotRotating, RotatingFrameCompensation.ClassifyPair(a, b));
            Assert.Equal(0.0, RotatingFrameCompensation.FrameTurnDegrees(a, b));
            var p0 = new Vector3d(1.5e9, -2.25e7, 3.125e9);
            var p1 = new Vector3d(1.51e9, -2.2e7, 3.12e9);
            Assert.Equal((p1 - p0).magnitude, RotatingFrameCompensation.InertialStepMeters(p0, p1, 0.0));
            Assert.Equal((p1 - p0).magnitude, RotatingFrameCompensation.EitherFrameStepMeters(p0, p1, 0.0));
            Assert.Equal(string.Empty,
                RotatingFrameCompensation.FormatFrameTurnSuffix(RotatingFrameCompensation.PairKind.NotRotating, 0.0));

            var w0 = new Vector3(1234.5f, -6.25f, 9876.125f);
            var w1 = new Vector3(1300.0f, -7.0f, 9800.5f);
            double d = GhostRenderTrace.ResolvePoseDeltaMeters(true, w0, a, w1, b, out bool changed);
            Assert.False(changed);
            Assert.Equal((double)Vector3.Distance(w0, w1), d);
            Assert.Equal((double)(w1 - w0).magnitude,
                ParsekFlightGhostPositioner.ResolveLoopSeamJumpMeters(w0, a, w1, b));
            Assert.Equal(0.0, GhostRenderTrace.ResolvePoseDeltaMeters(false, w0, a, w1, b, out changed));
        }

        [Fact]
        public void RegimeOrMainBodyChange_IsNotCompensatedAndFlagged()
        {
            var rot = Rotating(10.0);
            var flat = new RotatingFrameSample { Rotating = false, MainBodyName = "Kerbin", InverseRotAngleDeg = 10.0 };
            var otherBody = Rotating(11.0);
            otherBody.MainBodyName = "Mun";
            Assert.Equal(RotatingFrameCompensation.PairKind.RegimeChanged, RotatingFrameCompensation.ClassifyPair(rot, flat));
            Assert.Equal(RotatingFrameCompensation.PairKind.RegimeChanged, RotatingFrameCompensation.ClassifyPair(flat, rot));
            Assert.Equal(RotatingFrameCompensation.PairKind.RegimeChanged, RotatingFrameCompensation.ClassifyPair(rot, otherBody));
            Assert.Equal(0.0, RotatingFrameCompensation.FrameTurnDegrees(rot, otherBody));

            var w0 = new Vector3(1e6f, 0f, 2e6f);
            var w1 = new Vector3(3e6f, 0f, 2e6f);
            double d = GhostRenderTrace.ResolvePoseDeltaMeters(true, w0, rot, w1, flat, out bool changed);
            Assert.True(changed);
            Assert.Equal((double)Vector3.Distance(w0, w1), d);
        }

        [Fact]
        public void HeldOrbitGhost_LoopSeamJumpIsTheFrameChord_CompensatedBelowTheFloor()
        {
            // V3L: a loop ghost HELD at one playback UT on a heliocentric orbit, |r_xz| ~6e9 m from
            // Kerbin, moved 333e6 m per 200 s frame in the raw world delta.
            Vector3d centre = new Vector3d(-12.0, 3.0, 40.0);
            Vector3d inertialRel = new Vector3d(4.2e9, 1.0e8, -4.3e9);
            double dt = 200.0;
            double turnDeg = 360.0 * dt / KerbinRotationPeriod;
            Vector3d prevRel = IntegrateCross(inertialRel, -KerbinAngularVelocity, -dt);
            Vector3 prevPos = (Vector3)(centre + prevRel);
            Vector3 nowPos = (Vector3)(centre + inertialRel);
            var prevFrame = Rotating(100.0, centre);
            var nowFrame = Rotating(100.0 + turnDeg, centre);

            double raw = (nowPos - prevPos).magnitude;
            Assert.InRange(raw, 3.0e8, 3.6e8);
            double jump = ParsekFlightGhostPositioner.ResolveLoopSeamJumpMeters(prevPos, prevFrame, nowPos, nowFrame);
            // Float world positions carry ~1 km of grid noise at 6e9 m; the chord is gone.
            Assert.InRange(jump, 0.0, 5e3);
            Assert.True(GhostRenderTrace.IsLoopSeamTeleport(raw, 15000.0, dt, 10, 9, -1, 1.0));
            Assert.False(GhostRenderTrace.IsLoopSeamTeleport(jump, 15000.0, dt, 10, 9, -1, 1.0));

            double d = GhostRenderTrace.ResolvePoseDeltaMeters(true, prevPos, prevFrame, nowPos, nowFrame, out bool changed);
            Assert.False(changed);
            Assert.InRange(d, 0.0, 5e3);
        }

        [Fact]
        public void BodyFixedGhost_StillInTheRotatingWorld_ReadsNoMotion_RealTeleportStillLarge()
        {
            // A landed ghost on the main body is static in the rotating world: the either-frame
            // step keeps the raw zero instead of inventing the chord.
            Vector3d centre = new Vector3d(0.0, 0.0, 0.0);
            Vector3d pos = new Vector3d(600000.0, 1000.0, 2000.0);
            double turnDeg = 360.0 * 2000.0 / KerbinRotationPeriod;
            Assert.Equal(0.0, RotatingFrameCompensation.EitherFrameWorldStepMeters(pos, centre, pos, centre, turnDeg));
            Assert.True(RotatingFrameCompensation.InertialWorldStepMeters(pos, centre, pos, centre, turnDeg) > 3e5);
            // A 1e7 m teleport is large whichever frame the ghost was in.
            Vector3d jumped = pos + new Vector3d(0.0, 1e7, 0.0);
            Assert.True(RotatingFrameCompensation.EitherFrameWorldStepMeters(pos, centre, jumped, centre, turnDeg) > 9.9e6);
        }

        [Fact]
        public void CarryWorldForward_RebasesOnTheCurrentCentre()
        {
            // A floating-origin shift between the samples moves the centre and the ghost together.
            Vector3d shift = new Vector3d(5000.0, -200.0, 75.0);
            Vector3d prevCentre = new Vector3d(10.0, 20.0, 30.0);
            Vector3d rel = new Vector3d(1e8, 0.0, 2e8);
            Vector3d carried = RotatingFrameCompensation.CarryWorldForward(prevCentre + rel, prevCentre, prevCentre + shift, 0.0);
            Assert.InRange((carried - (prevCentre + shift + rel)).magnitude, 0.0, 1e-6);
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(33.4, 33.4)]
        [InlineData(-326.6, 33.4)]
        [InlineData(190.0, -170.0)]
        [InlineData(-180.0, 180.0)]
        [InlineData(540.0, 180.0)]
        [InlineData(double.NaN, 0.0)]
        public void FoldDegrees_IntoHalfOpenRange(double input, double expected)
        {
            Assert.InRange(RotatingFrameCompensation.FoldDegrees(input) - expected, -1e-9, 1e-9);
        }

        [Fact]
        public void FrameTurnSuffix_IsInvariantCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(" frameRot=33.4113",
                    RotatingFrameCompensation.FormatFrameTurnSuffix(
                        RotatingFrameCompensation.PairKind.Rotating, 33.41128));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
