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
    /// Following the recording (docs/dev/design-ghost-attitude-seams.md section 5): the coast
    /// attitude plan (runs, the lead and its sources, the pre-turn target), the pre-turn, the
    /// aligned-change ease and the capped ease clock in <see cref="GhostAttitudeSeams"/>.
    /// </summary>
    [Collection("Sequential")]
    public class GhostCoastAttitudeTests : IDisposable
    {
        private const double Radius = 600000.0;
        private static readonly Func<string, double> KerbinRadius = name => name == "Kerbin" ? Radius : 200000.0;
        private static readonly Vector3 NoseUp = Vector3.up;

        private readonly List<string> logLines = new List<string>();
        private double logClock;

        public GhostCoastAttitudeTests()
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

        // ---------------- body-local convention ----------------

        [Fact]
        public void BodyLocalPosition_IsStockRelSurfacePosition()
        {
            // Decompiled KSP 1.12.5 CelestialBody.GetRelSurfaceNVector(lat, lon) =
            // Planetarium.SphericalVector(lat, lon).xzy, SphericalVector = (cos lat cos lon,
            // cos lat sin lon, sin lat): y is the spin axis (north), lon 0 is +x, lon 90 is +z.
            // GetWorldSurfacePosition = BodyFrame.LocalToWorld(rel.xzy).xzy + position with
            // bodyTransform.rotation = BodyFrame.Rotation.swizzle, so this is the frame
            // srfRelRotation = Inverse(bodyTransform.rotation) * transform.rotation lives in.
            AssertVector(new Vector3d(Radius + 100.0, 0, 0), GhostCoastAttitudePlan.BodyLocalPosition(0, 0, 100.0, Radius));
            AssertVector(new Vector3d(0, Radius, 0), GhostCoastAttitudePlan.BodyLocalPosition(90, 0, 0, Radius));
            AssertVector(new Vector3d(0, -Radius, 0), GhostCoastAttitudePlan.BodyLocalPosition(-90, 30, 0, Radius));
            AssertVector(new Vector3d(0, 0, Radius), GhostCoastAttitudePlan.BodyLocalPosition(0, 90, 0, Radius));
            double s = Math.Sqrt(0.5) * Radius;
            AssertVector(new Vector3d(0, s, s), GhostCoastAttitudePlan.BodyLocalPosition(45, 90, 0, Radius));
        }

        // ---------------- trajectory builders ----------------

        /// <summary>F0 at lat 0 lon 0 moving east (+z body-local), nose (root +Y) turned so its cos is <paramref name="cos"/>.</summary>
        private static List<TrajectoryPoint> EastboundFrames(double ut, double cos, string body = "Kerbin", double f1Dt = 1.0)
        {
            // Turn +Y about +X: (0, cos a, sin a). Choose a with sin a = cos.
            float angle = (float)(Math.Asin(cos) * 180.0 / Math.PI);
            Quaternion rot = TrajectoryMath.PureAngleAxis(angle, Vector3.right);
            Vector3 nose = TrajectoryMath.PureRotateVector(rot, NoseUp);
            Assert.True(Math.Abs(nose.z - cos) < 1e-3, "builder nose z " + nose.z);
            return new List<TrajectoryPoint>
            {
                Point(ut, 0.0, rot, body),
                Point(ut + f1Dt, 0.01, rot, body),
                Point(ut + 2.0, 0.02, rot, body),
            };
        }

        private static TrajectoryPoint Point(double ut, double lon, Quaternion rot, string body)
            => new TrajectoryPoint { ut = ut, latitude = 0.0, longitude = lon, altitude = 80000.0, rotation = rot, bodyName = body };

        private static TrackSection Absolute(List<TrajectoryPoint> frames, TrackSectionSource source = TrackSectionSource.Active)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                source = source,
            };

        private static TrackSection Relative(List<TrajectoryPoint> frames)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                anchorRecordingId = "anchor",
            };

        private static OrbitSegment Segment(double start, double end, double ofrCos, string body = "Kerbin")
        {
            var seg = new OrbitSegment { startUT = start, endUT = end, semiMajorAxis = 700000.0, bodyName = body };
            if (!double.IsNaN(ofrCos))
            {
                float angle = (float)(Math.Asin(ofrCos) * 180.0 / Math.PI);
                seg.orbitalFrameRotation = TrajectoryMath.PureAngleAxis(angle, Vector3.right);
            }
            return seg;
        }

        private static TrackSection Checkpoint(params OrbitSegment[] segs)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = segs[0].startUT,
                endUT = segs[segs.Length - 1].endUT,
                checkpoints = segs.ToList(),
                source = TrackSectionSource.Checkpoint,
            };

        private static MockTrajectory Traj(string id, params TrackSection[] sections)
        {
            var t = new MockTrajectory { RecordingId = id, TrackSections = sections.ToList() };
            t.EndUTOverride = sections[sections.Length - 1].endUT;
            return t;
        }

        /// <summary>Physics 0-10, coast 10-100 (warp-in cos <paramref name="ofrCos"/>), then the end section.</summary>
        private static MockTrajectory OneCoast(double ofrCos, TrackSection end)
            => Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, ofrCos)), end);

        // ---------------- lead sources ----------------

        [Fact]
        public void NextRecorded_WinsOverWarpIn()
        {
            // Warp-in says prograde (+0.96), the ship came out of warp retrograde (-0.86):
            // the recording's real turn-around, which 2a must win (a lander in the 1.0.4 play test).
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.96, Absolute(EastboundFrames(100.0, -0.86))), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, 0.96));
            Assert.True(run.Valid);
            Assert.Equal(-1, run.Lead);
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.InRange(run.Cos, -0.87, -0.85);
            Assert.Equal(2.0, run.StartUT);
            Assert.Equal(100.0, run.EndUT);
            Assert.True(run.HasPreTurn);
            Assert.Equal("Kerbin", run.PreTurnBodyName);
            Assert.Equal(100.0, run.PreTurnUT);
        }

        [Theory]
        [InlineData(0.31, 1, "next-recorded")]
        [InlineData(-0.31, -1, "next-recorded")]
        [InlineData(0.29, -1, "warp-in")]
        [InlineData(-0.29, -1, "warp-in")]
        public void NextRecorded_NeedsCosAtLeastThreshold(double endCos, int expectedLead, string expectedSource)
        {
            // Warp-in is retro at -0.9: a sub-threshold end frame falls through to it, a passing
            // one sets the lead by its own sign.
            var plan = GhostCoastAttitudePlan.Build(OneCoast(-0.9, Absolute(EastboundFrames(100.0, endCos))), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, -0.9));
            Assert.Equal(expectedSource, GhostCoastAttitudePlan.SourceToken(run.Source));
            Assert.Equal(expectedLead, run.Lead);
            // The pre-turn target exists either way: a normal or radial burn still turns before it.
            Assert.True(run.HasPreTurn);
        }

        [Theory]
        [InlineData(0.31, 1, "warp-in")]
        [InlineData(-0.31, -1, "warp-in")]
        [InlineData(0.29, 1, "default")]
        [InlineData(-0.29, 1, "default")]
        public void WarpIn_NeedsCosAtLeastThreshold(double ofrCos, int expectedLead, string expectedSource)
        {
            // An open run (no frame after it): only the warp-in attitude can say.
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, ofrCos)));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius).Resolve(50.0, Segment(10.0, 100.0, ofrCos));
            Assert.Equal(expectedLead, run.Lead);
            Assert.Equal(expectedSource, GhostCoastAttitudePlan.SourceToken(run.Source));
            Assert.True(double.IsPositiveInfinity(run.EndUT));
            Assert.False(run.HasPreTurn);
            Assert.InRange(run.Cos, ofrCos - 0.01, ofrCos + 0.01);
        }

        [Fact]
        public void NoOfr_NoEndFrame_IsDefaultEnginesBehind()
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, double.NaN)));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius).Resolve(50.0, Segment(10.0, 100.0, double.NaN));
            Assert.Equal(1, run.Lead);
            Assert.Equal(GhostCoastLeadSource.Default, run.Source);
            Assert.True(double.IsNaN(run.Cos));
            Assert.Equal("Coast attitude: rec=rec run=[2.0,open] lead=engines-behind source=default cos=n/a",
                GhostAttitudeSeams.FormatCoastLine("rec", run));
        }

        [Fact]
        public void WarpIn_ReadsTheRunsFirstPlacement_NotALaterSegment()
        {
            // An SOI change inside one coast: the second segment's ofr (stamped at the change)
            // says prograde, the first says retro. One lead per run, from the first.
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)),
                Checkpoint(Segment(10.0, 60.0, -0.95, "Kerbin")),
                Checkpoint(Segment(60.0, 100.0, 0.95, "Mun")));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius);
            GhostCoastRun early = plan.Resolve(30.0, Segment(10.0, 60.0, -0.95, "Kerbin"));
            GhostCoastRun late = plan.Resolve(80.0, Segment(60.0, 100.0, 0.95, "Mun"));
            Assert.Equal(-1, early.Lead);
            Assert.Equal(-1, late.Lead);
            Assert.Equal(early.StartUT, late.StartUT);
        }

        [Fact]
        public void RunBoundaries_SplitAtPhysicsStretches()
        {
            var traj = Traj("rec",
                Absolute(EastboundFrames(0.0, 1.0)),
                Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(EastboundFrames(100.0, -0.9)),
                Checkpoint(Segment(110.0, 200.0, 0.9)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius);
            GhostCoastRun first = plan.Resolve(50.0, Segment(10.0, 100.0, 0.9));
            GhostCoastRun second = plan.Resolve(150.0, Segment(110.0, 200.0, 0.9));
            Assert.Equal(2.0, first.StartUT);
            Assert.Equal(100.0, first.EndUT);
            Assert.Equal(-1, first.Lead);
            Assert.Equal(102.0, second.StartUT);
            Assert.True(double.IsPositiveInfinity(second.EndUT));
            Assert.Equal(1, second.Lead);
            Assert.Equal(GhostCoastLeadSource.WarpIn, second.Source);
            Assert.Equal(3, plan.RunCountForTesting);
            // A placement at the end frame's own UT still belongs to the run it ends.
            Assert.Equal(100.0, plan.Resolve(100.0, Segment(10.0, 100.0, 0.9)).EndUT);
        }

        [Fact]
        public void RelativeRunEnd_GivesNoNextRecordedAndNoPreTurn()
        {
            var plan = GhostCoastAttitudePlan.Build(OneCoast(-0.9, Relative(EastboundFrames(100.0, 0.9))), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, -0.9));
            Assert.Equal(100.0, run.EndUT);
            Assert.False(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(-1, run.Lead);
        }

        [Fact]
        public void PredictedRunEnd_GivesNoNextRecorded()
        {
            var plan = GhostCoastAttitudePlan.Build(
                OneCoast(double.NaN, Absolute(EastboundFrames(100.0, -0.9), TrackSectionSource.Predicted)), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, double.NaN));
            Assert.False(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.Default, run.Source);
        }

        [Fact]
        public void EndFrameOnAnotherBody_IsSkipped()
        {
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.9, Absolute(EastboundFrames(100.0, -0.9, body: "Mun"))), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, 0.9));
            Assert.False(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(1, run.Lead);
        }

        [Fact]
        public void EndFrameWithoutALaterFrame_PreTurnsButReadsNoLead()
        {
            var frames = EastboundFrames(100.0, -0.9);
            frames.RemoveRange(1, 2);
            frames.Add(Point(100.02, 0.0001, frames[0].rotation, "Kerbin"));
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.9, Absolute(frames)), NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, 0.9));
            Assert.True(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
        }

        [Fact]
        public void ContinuationCoast_ReadsThePlacementsOwnSegment()
        {
            // The recording ends in physics frames; the coast past its end is its own run.
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius);
            GhostCoastRun run = plan.Resolve(500.0, Segment(2.0, 1000.0, -0.8));
            Assert.Equal(-1, run.Lead);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(2.0, run.StartUT);
        }

        [Fact]
        public void NoTrajectory_ReadsThePlacementsSegment()
        {
            GhostCoastRun run = GhostCoastAttitudePlan.Build(null, NoseUp, KerbinRadius).Resolve(5.0, Segment(0.0, 10.0, -0.5));
            Assert.Equal(-1, run.Lead);
            Assert.True(double.IsNegativeInfinity(run.StartUT));
            Assert.Equal("[start,open]", GhostCoastAttitudePlan.FormatRunBounds(run));
        }

        [Fact]
        public void NoseAxis_SetsWhichEndLeads()
        {
            // The same recording read with an inverted nose leads the other way.
            var traj = OneCoast(0.9, Absolute(EastboundFrames(100.0, -0.9)));
            Assert.Equal(-1, GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius).Resolve(50.0, Segment(10.0, 100.0, 0.9)).Lead);
            Assert.Equal(1, GhostCoastAttitudePlan.Build(traj, -NoseUp, KerbinRadius).Resolve(50.0, Segment(10.0, 100.0, 0.9)).Lead);
        }

        [Fact]
        public void Plan_IsRebuiltWhenTheTrajectoryGrows()
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius);
            Assert.True(plan.IsCurrentFor(traj, NoseUp));
            Assert.False(plan.IsCurrentFor(traj, -NoseUp));

            var seams = new GhostAttitudeSeams();
            GhostCoastRun open = seams.ResolveCoastRun(traj, NoseUp, 50.0, Segment(10.0, 100.0, 0.9), KerbinRadius);
            Assert.True(double.IsPositiveInfinity(open.EndUT));
            Assert.Equal(1, seams.CachedPlanCountForTesting);

            traj.TrackSections.Add(Absolute(EastboundFrames(100.0, -0.9)));
            traj.EndUTOverride = 102.0;
            logClock = 10.0;
            Assert.False(plan.IsCurrentFor(traj, NoseUp));
            GhostCoastRun closed = seams.ResolveCoastRun(traj, NoseUp, 50.0, Segment(10.0, 100.0, 0.9), KerbinRadius);
            Assert.Equal(100.0, closed.EndUT);
            Assert.Equal(-1, closed.Lead);
            Assert.Equal(1, seams.CachedPlanCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[GhostAttitude]") && l.Contains("Coast attitude plan rebuilt: rec=rec"));
        }

        // ---------------- seams: frames ----------------

        private static readonly Quaternion AlignedRot = Quaternion.identity;
        private static readonly Quaternion EndRot = TrajectoryMath.PureAngleAxis(150f, Vector3.right);

        private static GhostCoastPlacement Coast(double runStart, double runEnd, int lead, double segStart,
            bool preTurn = true, string body = "Kerbin")
        {
            return new GhostCoastPlacement
            {
                Run = new GhostCoastRun
                {
                    Valid = true,
                    StartUT = runStart,
                    EndUT = runEnd,
                    Lead = lead,
                    Source = GhostCoastLeadSource.NextRecorded,
                    Cos = -0.9,
                    HasPreTurn = preTurn,
                    PreTurnBodyName = body,
                    PreTurnUT = runEnd,
                    PreTurnSurfaceRelative = EndRot,
                },
                SegmentStartUT = segStart,
                PreTurnTargetBodyFixed = EndRot,
            };
        }

        private GhostAttitudeFrame Frame(bool aligned, Quaternion target, double ut, float realTime, int frame,
            GhostCoastPlacement coast = default(GhostCoastPlacement), float rate = 1f, bool watched = true)
        {
            logClock = realTime;
            return new GhostAttitudeFrame
            {
                GhostId = 7,
                RecordingId = "recA",
                Aligned = aligned,
                Target = target,
                BodyRotation = Quaternion.identity,
                BodyName = "Kerbin",
                BodyRelativePosition = new Vector3d(700000.0 + ut * 100.0, 0.0, 0.0),
                PlaybackUT = ut,
                RealTime = realTime,
                FrameCount = frame,
                Watched = watched,
                Coast = coast,
                WarpRate = rate,
            };
        }

        private static float Angle(Quaternion a, Quaternion b) => TrajectoryMath.ComputeQuaternionAngleDegrees(a, b);

        [Theory]
        [InlineData(3.0, 1f, true)]
        [InlineData(3.1, 1f, false)]
        [InlineData(149.0, 100f, true)]
        [InlineData(151.0, 100f, false)]
        [InlineData(4.0, 2f, false)]
        [InlineData(-0.1, 1f, false)]
        [InlineData(double.PositiveInfinity, 1f, false)]
        public void PreTurnStart_IsMaxOfThreeSecondsAndOnePointFiveRealSecondsOfWarp(double remaining, float rate, bool expected)
        {
            Assert.Equal(expected, GhostAttitudeSeams.ShouldStartPreTurn(remaining, rate));
        }

        [Fact]
        public void ClockStep_IsCappedAtATenth()
        {
            Assert.Equal(0.05f, GhostAttitudeSeams.ClockStep(0.05f));
            Assert.Equal(0.1f, GhostAttitudeSeams.ClockStep(2.0f));
            Assert.Equal(0f, GhostAttitudeSeams.ClockStep(-1f));
            Assert.Equal(0f, GhostAttitudeSeams.ClockStep(float.NaN));
        }

        /// <summary>Plays aligned frames at 0.1 s real / 0.1 s game from <paramref name="ut0"/>; returns the applied attitudes.</summary>
        private List<Quaternion> PlayAligned(GhostAttitudeSeams seams, ref int frame, ref float rt, double ut0, int count,
            GhostCoastPlacement coast, float rate = 1f, double utStep = 0.1)
        {
            var applied = new List<Quaternion>();
            for (int i = 0; i < count; i++)
            {
                seams.BeginFrame(7, rt);
                applied.Add(seams.Resolve(Frame(true, AlignedRot, ut0 + i * utStep, rt, frame, coast, rate)));
                frame++;
                rt += 0.1f;
            }
            return applied;
        }

        [Fact]
        public void PreTurn_StartsNearTheRunEnd_IsMonotone_HoldsAndMeetsTheSeam()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 100.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            // 95.0 .. 96.9: 5 s and more before the end, nothing happens.
            List<Quaternion> before = PlayAligned(seams, ref frame, ref rt, 95.0, 20, coast);
            Assert.All(before, q => Assert.True(Angle(q, AlignedRot) < 0.01f));
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude pre-turn:"));

            // 97.0 onward: the turn starts at 3 s left and runs 1.5 s of real time.
            List<Quaternion> turn = PlayAligned(seams, ref frame, ref rt, 97.0, 25, coast);
            float last = float.MaxValue;
            foreach (Quaternion q in turn)
            {
                float toTarget = Angle(q, EndRot);
                Assert.True(toTarget <= last + 1e-3f, "the pre-turn went backwards");
                last = toTarget;
            }
            Assert.True(last < 0.01f, "the pre-turn holds the run's end attitude: " + last);
            Assert.Contains(logLines, l => l.Contains("[INFO][GhostAttitude]")
                && l.Contains("Attitude pre-turn: rec=recA runEnd=100.0 remainingGame=3.0 rate=1 jumpDeg=150.0 ut=97.0"));
            string done = logLines.Single(l => l.Contains("Attitude pre-turn done: rec=recA"));
            Match m = Regex.Match(done, @"maxStepDeg=([0-9.]+) frames=([0-9]+) leftGame=([0-9.]+)");
            Assert.True(m.Success, done);
            Assert.InRange(float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 5f, 17f);
            Assert.InRange(double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), 1.3, 1.6);

            // The seam: the Recorded placement shows the same end attitude, so there is no ease.
            seams.BeginFrame(7, rt);
            Quaternion atSeam = seams.Resolve(Frame(false, EndRot, 100.0, rt, frame));
            Assert.True(Angle(atSeam, EndRot) < 0.01f);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec=recA"));
        }

        [Fact]
        public void PreTurn_WarpDropDoesNotSwingItBack()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 10000.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            // At 100x the turn starts 150 s out.
            PlayAligned(seams, ref frame, ref rt, 9860.0, 5, coast, rate: 100f, utStep: 10.0);
            Assert.Contains(logLines, l => l.Contains("Attitude pre-turn: rec=recA") && l.Contains("rate=100"));
            // Then warp drops to 1x with 100 s left: the turn keeps going forward.
            List<Quaternion> after = PlayAligned(seams, ref frame, ref rt, 9900.1, 20, coast, rate: 1f);
            float last = float.MaxValue;
            foreach (Quaternion q in after)
            {
                float toTarget = Angle(q, EndRot);
                Assert.True(toTarget <= last + 1e-3f);
                last = toTarget;
            }
            Assert.True(last < 0.01f);
        }

        [Fact]
        public void PreTurn_Unfinished_HandsOverToTheSeamEase()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 100.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            List<Quaternion> turn = PlayAligned(seams, ref frame, ref rt, 99.0, 6, coast);
            Quaternion shown = turn[turn.Count - 1];
            float shownToEnd = Angle(shown, EndRot);
            Assert.True(shownToEnd > 10f && shownToEnd < 140f, "mid-turn: " + shownToEnd);

            seams.BeginFrame(7, rt);
            Quaternion first = seams.Resolve(Frame(false, EndRot, 100.0, rt, frame));
            Assert.True(Angle(first, shown) < 0.01f, "the seam ease starts from what is on screen");
            Match m = Regex.Match(logLines.Single(l => l.Contains("Attitude seam: rec=recA from=Aligned to=Recorded")),
                @"jumpDeg=([0-9.]+)");
            Assert.InRange(float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), shownToEnd - 0.5f, shownToEnd + 0.5f);
        }

        [Fact]
        public void PreTurn_AlreadyThere_IsSkipped()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 100.0, 1, 10.0);
            coast.PreTurnTargetBodyFixed = AlignedRot;
            int frame = 0;
            float rt = 0f;
            List<Quaternion> turn = PlayAligned(seams, ref frame, ref rt, 98.0, 10, coast);
            Assert.All(turn, q => Assert.True(Angle(q, AlignedRot) < 0.01f));
            Assert.Contains(logLines, l => l.Contains("Attitude pre-turn skipped: rec=recA") && l.Contains("reason=already-there"));
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude pre-turn: rec="));
        }

        [Fact]
        public void PreTurn_NoTarget_OrOtherBody_DoesNothing()
        {
            var seams = new GhostAttitudeSeams();
            int frame = 0;
            float rt = 0f;
            List<Quaternion> a = PlayAligned(seams, ref frame, ref rt, 98.0, 5, Coast(0.0, 100.0, 1, 10.0, preTurn: false));
            List<Quaternion> b = PlayAligned(seams, ref frame, ref rt, 98.5, 5, Coast(0.0, 100.0, 1, 10.0, body: "Mun"));
            Assert.All(a.Concat(b), q => Assert.True(Angle(q, AlignedRot) < 0.01f));
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude pre-turn"));
        }

        [Fact]
        public void PreTurn_UtBackwards_StopsIt()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 100.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            PlayAligned(seams, ref frame, ref rt, 98.0, 5, coast);
            // Loop restart: back to the run's start, far from its end.
            seams.BeginFrame(7, rt);
            Quaternion applied = seams.Resolve(Frame(true, AlignedRot, 20.0, rt, frame, coast));
            Assert.True(Angle(applied, AlignedRot) < 0.01f);
            Assert.Contains(logLines, l => l.Contains("Attitude seam skipped: rec=recA reason=ut-backwards"));
        }

        // ---------------- rule 4: every aligned change eases ----------------

        [Theory]
        [InlineData("lead")]
        [InlineData("segment")]
        [InlineData("run")]
        public void AlignedChange_Eases(string what)
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement a = Coast(0.0, 1000.0, 1, 10.0, preTurn: false);
            int frame = 0;
            float rt = 0f;
            PlayAligned(seams, ref frame, ref rt, 50.0, 3, a);
            GhostCoastPlacement b = a;
            if (what == "lead") b.Run.Lead = -1;
            if (what == "segment") b.SegmentStartUT = 60.0;
            if (what == "run") { b.Run.StartUT = 40.0; }
            Quaternion newTarget = TrajectoryMath.PureAngleAxis(120f, Vector3.right);

            float last = float.MaxValue;
            float firstAngle = -1f;
            for (int i = 0; i < 20; i++)
            {
                seams.BeginFrame(7, rt);
                Quaternion q = seams.Resolve(Frame(true, newTarget, 50.3 + i * 0.1, rt, frame, b));
                float toTarget = Angle(q, newTarget);
                if (firstAngle < 0f) firstAngle = toTarget;
                Assert.True(toTarget <= last + 1e-3f);
                last = toTarget;
                frame++;
                rt += 0.1f;
            }
            Assert.True(firstAngle > 100f, "the change does not snap: " + firstAngle);
            Assert.True(last < 0.01f);
            Assert.Contains(logLines, l => l.Contains("[INFO][GhostAttitude]")
                && l.Contains("Attitude seam: rec=recA from=Aligned to=Aligned reason=" + what + " jumpDeg=120.0 ease=1.5s"));
        }

        [Fact]
        public void AlignedChange_DuringPreTurn_EasesFromScreen_AndHeldPreTurnIgnoresIt()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement a = Coast(0.0, 100.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            // 0.5 s into the pre-turn (it starts at 97.0).
            List<Quaternion> shown = PlayAligned(seams, ref frame, ref rt, 97.0, 6, a);
            Quaternion prev = shown[shown.Count - 1];
            Assert.True(Angle(prev, AlignedRot) > 5f, "the pre-turn is under way");

            // A segment change mid-turn moves the aligned base by 60 deg: no jump on screen.
            GhostCoastPlacement b = a;
            b.SegmentStartUT = 60.0;
            Quaternion newBase = TrajectoryMath.PureAngleAxis(60f, Vector3.forward);
            float maxStep = 0f;
            for (int i = 0; i < 20; i++)
            {
                seams.BeginFrame(7, rt);
                Quaternion q = seams.Resolve(Frame(true, newBase, 97.6 + i * 0.1, rt, frame, b));
                maxStep = Math.Max(maxStep, Angle(prev, q));
                prev = q;
                frame++;
                rt += 0.1f;
            }
            Assert.True(maxStep < 17f, "a mid-turn segment change jumped " + maxStep + " deg");
            Assert.Contains(logLines, l => l.Contains("Attitude seam: rec=recA from=Aligned to=Aligned reason=segment"));
            Assert.True(Angle(prev, EndRot) < 0.01f, "the pre-turn still ends on the run's end attitude: " + Angle(prev, EndRot));
            Assert.Contains(logLines, l => l.Contains("Attitude pre-turn done: rec=recA"));

            // Held: another segment change shows nothing new and starts no ease.
            int seamLines = logLines.Count(l => l.Contains("Attitude seam: rec=recA"));
            GhostCoastPlacement c = b;
            c.SegmentStartUT = 80.0;
            seams.BeginFrame(7, rt);
            Quaternion held = seams.Resolve(Frame(true, AlignedRot, 99.6, rt, frame, c));
            Assert.True(Angle(held, EndRot) < 0.01f, "held: " + Angle(held, EndRot));
            Assert.Equal(seamLines, logLines.Count(l => l.Contains("Attitude seam: rec=recA")));
        }

        [Fact]
        public void AlignedChange_TinyJump_NoEase()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement a = Coast(0.0, 1000.0, 1, 10.0, preTurn: false);
            int frame = 0;
            float rt = 0f;
            PlayAligned(seams, ref frame, ref rt, 50.0, 3, a);
            GhostCoastPlacement b = a;
            b.SegmentStartUT = 60.0;
            seams.BeginFrame(7, rt);
            Quaternion nearly = TrajectoryMath.PureAngleAxis(0.2f, Vector3.right);
            Assert.Equal(nearly, seams.Resolve(Frame(true, nearly, 50.3, rt, frame, b)));
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
        }

        [Fact]
        public void CoastLine_LoggedOncePerRun_InfoWhenWatched()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement a = Coast(2.0, 100.0, -1, 10.0, preTurn: false);
            int frame = 0;
            float rt = 0f;
            PlayAligned(seams, ref frame, ref rt, 50.0, 5, a);
            string line = logLines.Single(l => l.Contains("Coast attitude: rec=recA"));
            Assert.Contains("[INFO][GhostAttitude]", line);
            Assert.Contains("Coast attitude: rec=recA run=[2.0,100.0] lead=engines-ahead source=next-recorded cos=-0.90", line);
        }

        // ---------------- rule 5: capped ease clock ----------------

        [Fact]
        public void LongFrame_DoesNotFinishTheEase()
        {
            var seams = new GhostAttitudeSeams();
            int frame = 0;
            float rt = 0f;
            for (; frame < 3; frame++, rt += 0.1f)
            {
                seams.BeginFrame(7, rt);
                seams.Resolve(Frame(false, Quaternion.identity, frame * 0.1, rt, frame));
            }
            Quaternion flipped = TrajectoryMath.PureAngleAxis(161.6f, Vector3.right);
            seams.BeginFrame(7, rt);
            seams.Resolve(Frame(true, flipped, 0.3, rt, frame));
            frame++;
            // A 2 s hitch on the very next frame: the ease advances 0.1 s, not 2 s.
            rt += 2.0f;
            seams.BeginFrame(7, rt);
            Quaternion afterHitch = seams.Resolve(Frame(true, flipped, 2.3, rt, frame));
            float moved = Angle(afterHitch, Quaternion.identity);
            float expected = 161.6f * GhostAttitudeSeams.EaseWeight(0.1f);
            Assert.InRange(moved, expected - 1f, expected + 1f);
            Assert.True(moved < 10f, "one long frame turned the ghost " + moved + " deg");
            frame++;
            rt += 0.1f;
            for (int i = 0; i < 20; i++, frame++, rt += 0.1f)
            {
                seams.BeginFrame(7, rt);
                seams.Resolve(Frame(true, flipped, 2.4 + i * 0.1, rt, frame));
            }
            Match m = Regex.Match(logLines.Single(l => l.Contains("Attitude ease done: rec=recA")), @"maxStepDeg=([0-9.]+)");
            Assert.InRange(float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 5f, 17f);
        }

        [Fact]
        public void LongGap_NotConsecutive_StillStartsOver()
        {
            var seams = new GhostAttitudeSeams();
            seams.BeginFrame(7, 0f);
            seams.Resolve(Frame(false, Quaternion.identity, 0.0, 0f, 0));
            Quaternion flipped = TrajectoryMath.PureAngleAxis(90f, Vector3.right);
            seams.BeginFrame(7, 3f);
            Assert.Equal(flipped, seams.Resolve(Frame(true, flipped, 3.0, 3f, 30)));
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude seam: rec="));
        }

        private static void AssertVector(Vector3d expected, Vector3d actual)
        {
            Assert.True((expected - actual).magnitude < 1e-3,
                string.Format(CultureInfo.InvariantCulture, "expected ({0:F3},{1:F3},{2:F3}) got ({3:F3},{4:F3},{5:F3})",
                    expected.x, expected.y, expected.z, actual.x, actual.y, actual.z));
        }
    }
}
