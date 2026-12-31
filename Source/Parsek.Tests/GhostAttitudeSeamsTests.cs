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
    /// The ghost attitude seam rule (docs/dev/design-ghost-attitude-seams.md): the nose axis
    /// chooser, the aligned orbital-frame rotation, the display substitute, and the seam ease
    /// state machine with its watch hand-off seed and log lines.
    /// </summary>
    [Collection("Sequential")]
    public class GhostAttitudeSeamsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private double logClock;

        public GhostAttitudeSeamsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- nose axis chooser ----------------

        [Fact]
        public void ChooseNoseAxis_Engines_WinOverCommand()
        {
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                new Vector3(0f, 2f, 0f), 2, new Vector3(0f, 0f, 1f), 1, out GhostNoseAxisSource source);
            Assert.Equal(GhostNoseAxisSource.Engines, source);
            AssertVector(new Vector3(0f, 1f, 0f), nose);
        }

        [Fact]
        public void ChooseNoseAxis_OpposedEnginesCancel_FallsToCommand()
        {
            Vector3 engineSum = new Vector3(0f, 1f, 0f) + new Vector3(0f, -1f, 0f);
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                engineSum, 2, new Vector3(1f, 0f, 0f), 1, out GhostNoseAxisSource source);
            Assert.Equal(GhostNoseAxisSource.Command, source);
            AssertVector(new Vector3(1f, 0f, 0f), nose);
        }

        [Fact]
        public void ChooseNoseAxis_CommandOnly()
        {
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                Vector3.zero, 0, new Vector3(0f, 0f, 3f), 3, out GhostNoseAxisSource source);
            Assert.Equal(GhostNoseAxisSource.Command, source);
            AssertVector(new Vector3(0f, 0f, 1f), nose);
        }

        [Fact]
        public void ChooseNoseAxis_Nothing_IsRootUp()
        {
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                Vector3.zero, 0, Vector3.zero, 0, out GhostNoseAxisSource source);
            Assert.Equal(GhostNoseAxisSource.Root, source);
            AssertVector(Vector3.up, nose);
        }

        [Fact]
        public void ChooseNoseAxis_EverythingCancels_IsRootUp()
        {
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                Vector3.zero, 2, new Vector3(0f, 0.01f, 0f), 2, out GhostNoseAxisSource source);
            Assert.Equal(GhostNoseAxisSource.Root, source);
            AssertVector(Vector3.up, nose);
        }

        [Fact]
        public void Accumulator_SumsUnitDirections_AndIgnoresZero()
        {
            var acc = new GhostAttitudeAxisAccumulator();
            acc.AddEngine(new Vector3(0f, 5f, 0f));
            acc.AddEngine(Vector3.zero);
            acc.AddCommand(new Vector3(0f, 0f, 2f));
            Assert.Equal(1, acc.engineCount);
            Assert.Equal(1, acc.commandCount);
            AssertVector(new Vector3(0f, 1f, 0f), acc.engineSum);
            AssertVector(new Vector3(0f, 0f, 1f), acc.commandSum);
        }

        [Fact]
        public void FormatAxisChosenLine_IsTheLaneLiteral()
        {
            string line = GhostAttitudeAxes.FormatAxisChosenLine(
                "rec1", GhostNoseAxisSource.Engines, true, new Vector3(0f, 1f, 0f), 3, 1);
            Assert.Equal("Aligned attitude axis: rec=rec1 source=engines nose=(0.000,1.000,0.000) engines=3 command=1", line);
            string uncontrolled = GhostAttitudeAxes.FormatAxisChosenLine(
                "rec2", GhostNoseAxisSource.Engines, false, new Vector3(0f, 1f, 0f), 1, 0);
            Assert.Contains("source=uncontrolled", uncontrolled);
        }

        // ---------------- aligned orbital-frame rotation ----------------

        [Theory]
        [InlineData(0f, 1f, 0f)]
        [InlineData(0f, -1f, 0f)]
        [InlineData(0f, 0f, 1f)]
        [InlineData(0f, 0f, -1f)]
        [InlineData(0.6f, 0.8f, 0f)]
        public void AlignedRotation_PutsNoseOnVelocity_AndTopOnRadial(float nx, float ny, float nz)
        {
            Vector3 nose = new Vector3(nx, ny, nz).normalized;
            Quaternion ofr = GhostAttitudeAxes.ComputeAlignedFrameRotation(nose);

            Vector3 velocity = new Vector3(1f, 0f, 0f);
            Vector3 radial = new Vector3(0.3f, 1f, 0.2f).normalized; // not perpendicular
            Quaternion orbFrame = TrajectoryMath.PureLookRotation(velocity, radial);
            Quaternion ghostRot = TrajectoryMath.PureMultiply(orbFrame, ofr);

            AssertVector(velocity, TrajectoryMath.PureRotateVector(ghostRot, nose));
            Vector3 radialPerp = (radial - velocity * Vector3.Dot(radial, velocity)).normalized;
            Vector3 top = GhostAttitudeAxes.ResolveTopReference(nose);
            AssertVector(radialPerp, TrajectoryMath.PureRotateVector(ghostRot, top));
        }

        [Fact]
        public void TopReference_IsMinusZ_ThenPlusY_WhenNoseLiesOnZ()
        {
            AssertVector(new Vector3(0f, 0f, -1f), GhostAttitudeAxes.ResolveTopReference(Vector3.up));
            AssertVector(Vector3.up, GhostAttitudeAxes.ResolveTopReference(new Vector3(0f, 0f, 1f)));
            AssertVector(Vector3.up, GhostAttitudeAxes.ResolveTopReference(new Vector3(0f, 0f, -1f)));
        }

        [Fact]
        public void AlignedRotation_DegenerateNose_FallsBackToUp()
        {
            Quaternion zero = GhostAttitudeAxes.ComputeAlignedFrameRotation(Vector3.zero);
            Quaternion up = GhostAttitudeAxes.ComputeAlignedFrameRotation(Vector3.up);
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(zero, up) < 0.01f);
        }

        [Fact]
        public void AlignedSubstitute_DropsSpin_KeepsTheConic()
        {
            var seg = new OrbitSegment
            {
                startUT = 100.0,
                endUT = 200.0,
                semiMajorAxis = 700000.0,
                bodyName = "Kerbin",
                orbitalFrameRotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                angularVelocity = new Vector3(0f, 0.8f, 0f),
            };
            Assert.True(TrajectoryMath.IsSpinning(seg));
            Quaternion ofr = GhostAttitudeAxes.ComputeAlignedFrameRotation(Vector3.up);

            OrbitSegment display = GhostAttitudeAxes.ApplyAlignedSubstitute(seg, ofr, out bool hasOfr, out bool spinning);

            Assert.True(hasOfr);
            Assert.False(spinning);
            Assert.False(TrajectoryMath.IsSpinning(display));
            Assert.Equal(ofr, display.orbitalFrameRotation);
            Assert.Equal(seg.startUT, display.startUT);
            Assert.Equal(seg.semiMajorAxis, display.semiMajorAxis);
            Assert.Equal(seg.bodyName, display.bodyName);
            // The source segment is a value copy and stays recorded.
            Assert.Equal(new Vector3(0f, 0.8f, 0f), seg.angularVelocity);
        }

        // ---------------- seam ease ----------------

        private static readonly Quaternion RecordedRot = Quaternion.identity;
        private static readonly Quaternion AlignedRot = TrajectoryMath.PureAngleAxis(90f, Vector3.right);

        private GhostAttitudeFrame Frame(int id, bool aligned, Quaternion target, double ut, float realTime,
            int frame, Vector3d pos, bool watched = false, string rec = "recA")
        {
            logClock = realTime;
            return new GhostAttitudeFrame
            {
                GhostId = id,
                RecordingId = rec,
                Aligned = aligned,
                Target = target,
                BodyRotation = Quaternion.identity,
                BodyName = "Kerbin",
                BodyRelativePosition = pos,
                PlaybackUT = ut,
                RealTime = realTime,
                FrameCount = frame,
                Watched = watched,
            };
        }

        private static Vector3d Pos(double ut) => new Vector3d(700000.0 + ut * 2000.0, 0.0, 0.0);

        /// <summary>Plays n recorded frames at 0.1 s real / 0.1 s UT, returns the next frame index.</summary>
        private int PlayRecorded(GhostAttitudeSeams seams, int id, int frames, bool watched = false, string rec = "recA")
        {
            for (int i = 0; i < frames; i++)
            {
                seams.BeginFrame(watched ? id : 0, i * 0.1f);
                seams.Resolve(Frame(id, false, RecordedRot, i * 0.1, i * 0.1f, i, Pos(i * 0.1), watched, rec));
            }
            return frames;
        }

        [Fact]
        public void FirstFrame_NeverEases()
        {
            var seams = new GhostAttitudeSeams();
            seams.BeginFrame(0, 0f);
            Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, 0.0, 0f, 0, Pos(0)));
            Assert.Equal(AlignedRot, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam:"));
        }

        [Fact]
        public void ClassChange_StartsEase_ThatIsMonotoneAndDoneAfterEaseSeconds()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3, watched: true);

            float lastAngleToTarget = float.MaxValue;
            float firstAngle = -1f;
            for (int i = 0; i < 20; i++)
            {
                int f = frame + i;
                float rt = f * 0.1f;
                seams.BeginFrame(7, rt);
                Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, f * 0.1, rt, f, Pos(f * 0.1), watched: true));
                float angle = TrajectoryMath.ComputeQuaternionAngleDegrees(applied, AlignedRot);
                if (firstAngle < 0f) firstAngle = angle;
                Assert.True(angle <= lastAngleToTarget + 1e-3f, "ease moved away from the target at frame " + i);
                lastAngleToTarget = angle;
            }

            Assert.True(firstAngle > 80f, "the first eased frame still shows the recorded attitude: " + firstAngle);
            Assert.True(lastAngleToTarget < 0.01f);

            Assert.Contains(logLines, l => l.Contains("[INFO][GhostAttitude]")
                && l.Contains("Attitude seam: rec=recA from=Recorded to=Aligned jumpDeg=90.0 ease=1.5s ut=0.3"));
            string done = logLines.Single(l => l.Contains("Attitude ease done: rec=recA"));
            Assert.Contains("[INFO][GhostAttitude]", done);
            Match m = Regex.Match(done, @"maxStepDeg=([0-9.]+) frames=([0-9]+)");
            Assert.True(m.Success, done);
            float maxStep = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            // 90 deg over a 1.5 s smoothstep at 10 frames/s: the steepest step is 1.5 * 90 / 15 = 9 deg.
            Assert.InRange(maxStep, 5f, 10f);
            Assert.InRange(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 16, 17);
        }

        [Fact]
        public void ClassChange_NotWatched_LogsVerbose()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3);
            seams.BeginFrame(0, frame * 0.1f);
            Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, frame * 0.1, frame * 0.1f, frame, Pos(frame * 0.1)));
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(applied, AlignedRot) > 80f, "the ease starts from the shown attitude");
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][GhostAttitude]") && l.Contains("Attitude seam: rec=recA from=Recorded to=Aligned"));
        }

        [Fact]
        public void SameClass_NoEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3);
            seams.BeginFrame(0, frame * 0.1f);
            Quaternion applied = seams.Resolve(Frame(7, false, AlignedRot, frame * 0.1, frame * 0.1f, frame, Pos(frame * 0.1)));
            Assert.Equal(AlignedRot, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
        }

        [Fact]
        public void TinyJump_NoEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3);
            Quaternion nearly = TrajectoryMath.PureAngleAxis(0.2f, Vector3.right);
            seams.BeginFrame(0, frame * 0.1f);
            Quaternion applied = seams.Resolve(Frame(7, true, nearly, frame * 0.1, frame * 0.1f, frame, Pos(frame * 0.1)));
            Assert.Equal(nearly, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
        }

        [Fact]
        public void UnknownUt_IsNotBackwards()
        {
            // A re-apply entry that carries no playback UT (0) still eases.
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 5);
            seams.BeginFrame(0, frame * 0.1f);
            seams.Resolve(Frame(7, true, AlignedRot, 0.0, frame * 0.1f, frame, Pos(0.4)));
            Assert.DoesNotContain(logLines, l => l.Contains("reason=ut-backwards"));
            Assert.Contains(logLines, l => l.Contains("Attitude seam: rec=recA from=Recorded to=Aligned"));
        }

        [Fact]
        public void UtBackwards_NoEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 5);
            seams.BeginFrame(0, frame * 0.1f);
            Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, 0.05, frame * 0.1f, frame, Pos(0.05)));
            Assert.Equal(AlignedRot, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
            Assert.Contains(logLines, l => l.Contains("Attitude seam skipped: rec=recA reason=ut-backwards"));
        }

        [Fact]
        public void Teleport_NoEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3);
            seams.BeginFrame(0, frame * 0.1f);
            Vector3d far = Pos(frame * 0.1) + new Vector3d(0.0, 5.0e6, 0.0);
            Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, frame * 0.1, frame * 0.1f, frame, far));
            Assert.Equal(AlignedRot, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
            // The line names the attitude jump shown at once and the position jump that ruled it
            // a teleport; a Recorded -> Aligned change stays Verbose.
            string line = logLines.Single(l => l.Contains("Attitude seam skipped: rec=recA reason=teleport"));
            Assert.Contains("[VERBOSE][GhostAttitude]", line);
            Assert.Contains("Attitude seam skipped: rec=recA reason=teleport from=Recorded to=Aligned ut=0.3 jumpDeg=90.0 posJumpM=5000000", line);
        }

        [Theory]
        [InlineData(true, "[INFO][GhostAttitude]")]
        [InlineData(false, "[VERBOSE][GhostAttitude]")]
        public void Teleport_AlignedToRecorded_IsInfoWhenWatched(bool watched, string level)
        {
            // A warp-out that jumps the ghost past the teleport bound skips the burn-side seam:
            // the watched ghost's line is Info, so a lane can read the snap it shows.
            var seams = new GhostAttitudeSeams();
            int frame = 0;
            for (; frame < 3; frame++)
            {
                seams.BeginFrame(watched ? 7 : 0, frame * 0.1f);
                seams.Resolve(Frame(7, true, AlignedRot, frame * 0.1, frame * 0.1f, frame, Pos(frame * 0.1), watched));
            }
            seams.BeginFrame(watched ? 7 : 0, frame * 0.1f);
            Vector3d far = Pos((frame - 1) * 0.1) + new Vector3d(0.0, 0.0, 40000.0);
            Quaternion applied = seams.Resolve(Frame(7, false, RecordedRot, frame * 0.1, frame * 0.1f, frame, far, watched));
            Assert.Equal(RecordedRot, applied);
            string line = logLines.Single(l => l.Contains("Attitude seam skipped: rec=recA"));
            Assert.Contains(level, line);
            Assert.Contains("reason=teleport from=Aligned to=Recorded ut=0.3 jumpDeg=90.0 posJumpM=40000", line);
        }

        [Fact]
        public void SeamSkippedLine_PositionJumpAcrossBodiesIsNotApplicable()
        {
            Assert.Equal(
                "Attitude seam skipped: rec=r reason=ut-backwards from=Aligned to=Recorded ut=12.0 jumpDeg=3.5 posJumpM=n/a",
                GhostAttitudeSeams.FormatSeamSkippedLine("r", "ut-backwards", GhostAttitudeClass.Aligned,
                    GhostAttitudeClass.Recorded, 12.0, 3.5f, double.NaN));
        }

        [Fact]
        public void StaleGhost_StartsOverWithoutEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 7, 3);
            float later = frame * 0.1f + 3f;
            seams.BeginFrame(0, later);
            Quaternion applied = seams.Resolve(Frame(7, true, AlignedRot, frame * 0.1 + 3.0, later, frame + 30, Pos(frame * 0.1 + 3.0)));
            Assert.Equal(AlignedRot, applied);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
        }

        [Fact]
        public void EaseWeight_IsMonotoneAndClamped()
        {
            Assert.Equal(0f, GhostAttitudeSeams.EaseWeight(-1f));
            Assert.Equal(0f, GhostAttitudeSeams.EaseWeight(0f));
            Assert.Equal(1f, GhostAttitudeSeams.EaseWeight(GhostAttitudeSeams.EaseSeconds));
            Assert.Equal(1f, GhostAttitudeSeams.EaseWeight(10f));
            float last = 0f;
            for (int i = 1; i <= 30; i++)
            {
                float w = GhostAttitudeSeams.EaseWeight(i * 0.05f);
                Assert.True(w >= last);
                last = w;
            }
        }

        // ---------------- watch hand-off ----------------

        private void HandoffScenario(GhostAttitudeSeams seams, float delayRealSeconds, Vector3d offset,
            out Quaternion appliedB)
        {
            int frame = PlayRecorded(seams, 1, 5, watched: true, rec: "recA");
            float rt = (frame - 1) * 0.1f + delayRealSeconds;
            double ut = (frame - 1) * 0.1 + delayRealSeconds;
            seams.BeginFrame(2, rt);
            appliedB = seams.Resolve(Frame(2, true, AlignedRot, ut, rt, frame + 50,
                Pos((frame - 1) * 0.1) + offset, watched: true, rec: "recB"));
        }

        [Fact]
        public void WatchHandoff_NearAndSoon_SeedsTheEaseFromA()
        {
            var seams = new GhostAttitudeSeams();
            HandoffScenario(seams, 0.5f, new Vector3d(100.0, 0.0, 0.0), out Quaternion appliedB);

            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(appliedB, RecordedRot) < 1f,
                "B's first frame shows A's last attitude");
            Assert.Contains(logLines, l => l.Contains("[INFO][GhostAttitude]")
                && l.Contains("Attitude seam: watch handoff from=recA to=recB jumpDeg=90.0 ease=1.5s ut="));
        }

        [Fact]
        public void WatchHandoff_TooLate_Refused()
        {
            var seams = new GhostAttitudeSeams();
            HandoffScenario(seams, 2.5f, new Vector3d(100.0, 0.0, 0.0), out Quaternion appliedB);
            Assert.Equal(AlignedRot, appliedB);
            Assert.Contains(logLines, l => l.Contains("Attitude seam: watch handoff refused from=recA to=recB reason=time"));
        }

        [Fact]
        public void WatchHandoff_TooFar_Refused()
        {
            var seams = new GhostAttitudeSeams();
            HandoffScenario(seams, 0.5f, new Vector3d(50000.0, 0.0, 0.0), out Quaternion appliedB);
            Assert.Equal(AlignedRot, appliedB);
            Assert.Contains(logLines, l => l.Contains("Attitude seam: watch handoff refused from=recA to=recB reason=distance"));
        }

        [Fact]
        public void WatchHandoff_VesselMovedOnWhileBWasHidden_StillSeeds()
        {
            // B's first frame half a game second after A's last, at orbital speed (2239 m/s,
            // FW-22's Kerbal X): about 1.1 km along track, past the flat 1 km base.
            var seams = new GhostAttitudeSeams();
            HandoffScenario(seams, 0.5f, new Vector3d(2239.0 * 0.5, 0.0, 0.0), out Quaternion appliedB);
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(appliedB, RecordedRot) < 1f,
                "B's first frame shows A's last attitude");
            Assert.DoesNotContain(logLines, l => l.Contains("reason=distance"));
        }

        [Fact]
        public void NewGhost_NotWatched_GetsNoSeed()
        {
            var seams = new GhostAttitudeSeams();
            int frame = PlayRecorded(seams, 1, 5, watched: true, rec: "recA");
            float rt = frame * 0.1f;
            seams.BeginFrame(2, rt);
            Quaternion applied = seams.Resolve(Frame(3, true, AlignedRot, frame * 0.1, rt, frame,
                Pos(frame * 0.1), watched: false, rec: "recC"));
            Assert.Equal(AlignedRot, applied);
            // The hand-off is still pending: the watched ghost's first frame takes it.
            Quaternion appliedB = seams.Resolve(Frame(2, true, AlignedRot, frame * 0.1, rt, frame,
                Pos(frame * 0.1), watched: true, rec: "recB"));
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(appliedB, RecordedRot) < 1f);
            Assert.Contains(logLines, l => l.Contains("Attitude seam: watch handoff from=recA to=recB"));
        }

        // ---------------- the centre of mass a turn is about ----------------

        [Fact]
        public void MassCentre_OfACoast_IsKeptForTheTurnThatGoesOnAfterIt()
        {
            var seams = new GhostAttitudeSeams();
            var centre = new Vector3(0f, -11f, 0f);
            GhostAttitudeFrame At(int i, bool coast)
            {
                GhostAttitudeFrame f = Frame(7, coast, coast ? AlignedRot : RecordedRot, i * 0.1, i * 0.1f, i, Pos(i * 0.1));
                f.MassCentre = coast ? centre : (Vector3?)null;
                return f;
            }
            foreach (int i in new[] { 0, 1, 2, 3 })
            {
                seams.BeginFrame(0, i * 0.1f);
                GhostAttitudeFrame f = At(i, coast: i == 1 || i == 2);
                Quaternion shown = seams.Resolve(f);
                AssertVector(i == 0 ? Vector3.zero : centre, seams.MassCentreOf(f));
                if (i == 3)
                    Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(shown, RecordedRot) > 1f, "still turning");
            }
            // Hidden for a while: it starts over.
            GhostAttitudeFrame later = At(400, coast: false);
            seams.Resolve(later);
            AssertVector(Vector3.zero, seams.MassCentreOf(later));
        }

        [Theory]
        [InlineData(5u, true)]
        [InlineData(6u, false)]
        [InlineData(0u, false)]
        public void MassCentre_GoesOverWithTheWatch_OnlyToAGhostWithTheSameRootPart(uint nextRoot, bool goesOver)
        {
            var seams = new GhostAttitudeSeams();
            var centre = new Vector3(0f, -11f, 0f);
            for (int i = 0; i < 5; i++)
            {
                seams.BeginFrame(1, i * 0.1f);
                GhostAttitudeFrame a = Frame(1, true, AlignedRot, i * 0.1, i * 0.1f, i, Pos(i * 0.1), watched: true);
                a.MassCentre = centre;
                a.RootPart = 5u;
                seams.Resolve(a);
                seams.MassCentreOf(a);
            }
            seams.BeginFrame(2, 0.5f);
            GhostAttitudeFrame b = Frame(2, false, RecordedRot, 0.5, 0.5f, 5, Pos(0.5), watched: true, rec: "recB");
            b.RootPart = nextRoot;
            Quaternion shown = seams.Resolve(b);
            Assert.True(TrajectoryMath.ComputeQuaternionAngleDegrees(shown, AlignedRot) < 1f, "turns on from the ghost before it");
            AssertVector(goesOver ? centre : Vector3.zero, seams.MassCentreOf(b));
        }

        private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
        {
            Assert.True((expected - actual).magnitude < tolerance,
                string.Format(CultureInfo.InvariantCulture, "expected ({0:F4},{1:F4},{2:F4}) got ({3:F4},{4:F4},{5:F4})",
                    expected.x, expected.y, expected.z, actual.x, actual.y, actual.z));
        }
    }
}
