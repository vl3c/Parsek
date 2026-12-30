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
        private const double SunRadius = 261600000.0;
        private const double KerbinPeriod = 21549.425;
        private const double SunPeriod = 432000.0;
        private const double KerbinMu = 3.5316e12;
        private const double SunMu = 1.1723328e18;
        private static readonly Func<string, double> KerbinRadius
            = name => name == "Kerbin" ? Radius : name == "Sun" ? SunRadius : 200000.0;
        // Stock sidereal rotation periods (s); the Mun's is its orbital period (tidally locked).
        private static readonly Func<string, double> Periods
            = name => name == "Kerbin" ? KerbinPeriod : name == "Sun" ? SunPeriod : name == "Mun" ? 138984.38 : double.NaN;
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
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.96, Absolute(EastboundFrames(100.0, -0.86))), NoseUp, KerbinRadius, Periods);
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
            var plan = GhostCoastAttitudePlan.Build(OneCoast(-0.9, Absolute(EastboundFrames(100.0, endCos))), NoseUp, KerbinRadius, Periods);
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
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods).Resolve(50.0, Segment(10.0, 100.0, ofrCos));
            Assert.Equal(expectedLead, run.Lead);
            Assert.Equal(expectedSource, GhostCoastAttitudePlan.SourceToken(run.Source));
            Assert.True(double.IsPositiveInfinity(run.EndUT));
            Assert.False(run.HasPreTurn);
            Assert.InRange(run.Cos, ofrCos - 0.01, ofrCos + 0.01);
        }

        // catches: a looped ship that flew engines first turned round for the seconds between its recording's end and
        // its next recording (the orbit it is drawn on there carries no attitude), then turned back.
        [Theory]
        [InlineData(0.9, 1, "last-recorded")]
        [InlineData(-0.6, -1, "last-recorded")]
        [InlineData(0.29, 1, "default")]
        [InlineData(-0.29, 1, "default")]
        public void NoOfr_NoEndFrame_TakesTheLastRecordedAttitude(double cos, int expectedLead, string expectedSource)
        {
            TrackSection beside = Relative(EastboundFrames(0.0, 1.0));   // anchor-local, says nothing here
            beside.bodyFixedFrames = EastboundFrames(0.0, cos);
            foreach (TrackSection before in new[] { Absolute(EastboundFrames(0.0, cos)), beside })
            {
                GhostCoastAttitudePlan plan = GhostCoastAttitudePlan.Build(Traj("rec", before), NoseUp, KerbinRadius, Periods);
                // Past the recording's end the plan holds no segment: the placement's own is read.
                GhostCoastRun run = plan.Resolve(10.0, Segment(2.0, 20.0, double.NaN));
                Assert.Equal(expectedSource, GhostCoastAttitudePlan.SourceToken(run.Source));
                Assert.Equal(expectedLead, run.Lead);
                Assert.InRange(run.Cos, cos - 0.01, cos + 0.01);
                if (expectedSource == "default")
                    continue;
                // The same frames after a run give the same roll (rule 2a), so a ship that holds still does not roll.
                GhostCoastRun after = GhostCoastAttitudePlan.Build(OneCoast(double.NaN, Absolute(EastboundFrames(100.0, cos))),
                    NoseUp, KerbinRadius, Periods).Resolve(50.0, Segment(10.0, 100.0, double.NaN));
                Assert.Equal(GhostCoastLeadSource.NextRecorded, after.Source);
                Assert.Equal(after.RollDeg, run.RollDeg, 1);
            }
        }

        // catches: a lead read from a frame at another body, from anchor-local frames, or from one frame alone.
        [Fact]
        public void LastRecordedAttitude_NeedsTwoBodyFixedFramesOnTheRunsBody()
        {
            string Source(TrackSection before)
                => GhostCoastAttitudePlan.SourceToken(GhostCoastAttitudePlan.Build(Traj("rec", before), NoseUp, KerbinRadius, Periods)
                    .Resolve(10.0, Segment(2.0, 20.0, double.NaN)).Source);
            Assert.Equal("last-recorded", Source(Absolute(EastboundFrames(0.0, -1.0))));
            Assert.Equal("default", Source(Absolute(EastboundFrames(0.0, -1.0, "Mun"))));
            Assert.Equal("default", Source(Relative(EastboundFrames(0.0, -1.0))));
            Assert.Equal("default", Source(Absolute(EastboundFrames(0.0, -1.0).Take(1).ToList())));
        }

        [Fact]
        public void NoOfr_NoEndFrame_NothingBefore_IsDefaultEnginesBehind()
        {
            var traj = Traj("rec", Relative(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, double.NaN)));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods).Resolve(50.0, Segment(10.0, 100.0, double.NaN));
            Assert.Equal(1, run.Lead);
            Assert.Equal(GhostCoastLeadSource.Default, run.Source);
            Assert.True(double.IsNaN(run.Cos));
            Assert.Equal(0.0, run.RollDeg);
            Assert.Equal("Coast attitude: rec=rec run=[2.0,open] lead=engines-behind source=default cos=n/a rollDeg=0.0",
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
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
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
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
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
            var plan = GhostCoastAttitudePlan.Build(OneCoast(-0.9, Relative(EastboundFrames(100.0, 0.9))), NoseUp, KerbinRadius, Periods);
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
                OneCoast(double.NaN, Absolute(EastboundFrames(100.0, -0.9), TrackSectionSource.Predicted)), NoseUp, KerbinRadius, Periods);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, double.NaN));
            Assert.False(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.LastRecorded, run.Source);   // the frames before it, nose first
            Assert.Equal(1, run.Lead);
        }

        [Fact]
        public void EndFrameOnAnotherBody_IsSkipped()
        {
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.9, Absolute(EastboundFrames(100.0, -0.9, body: "Mun"))), NoseUp, KerbinRadius, Periods);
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
            var plan = GhostCoastAttitudePlan.Build(OneCoast(0.9, Absolute(frames)), NoseUp, KerbinRadius, Periods);
            GhostCoastRun run = plan.Resolve(50.0, Segment(10.0, 100.0, 0.9));
            Assert.True(run.HasPreTurn);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
        }

        [Fact]
        public void ContinuationCoast_ReadsThePlacementsOwnSegment()
        {
            // The recording ends in physics frames; the coast past its end is its own run.
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
            GhostCoastRun run = plan.Resolve(500.0, Segment(2.0, 1000.0, -0.8));
            Assert.Equal(-1, run.Lead);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(2.0, run.StartUT);
        }

        [Fact]
        public void NoTrajectory_ReadsThePlacementsSegment()
        {
            GhostCoastRun run = GhostCoastAttitudePlan.Build(null, NoseUp, KerbinRadius, Periods).Resolve(5.0, Segment(0.0, 10.0, -0.5));
            Assert.Equal(-1, run.Lead);
            Assert.True(double.IsNegativeInfinity(run.StartUT));
            Assert.Equal("[start,open]", GhostCoastAttitudePlan.FormatRunBounds(run));
        }

        [Fact]
        public void NoseAxis_SetsWhichEndLeads()
        {
            // The same recording read with an inverted nose leads the other way.
            var traj = OneCoast(0.9, Absolute(EastboundFrames(100.0, -0.9)));
            Assert.Equal(-1, GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods).Resolve(50.0, Segment(10.0, 100.0, 0.9)).Lead);
            Assert.Equal(1, GhostCoastAttitudePlan.Build(traj, -NoseUp, KerbinRadius, Periods).Resolve(50.0, Segment(10.0, 100.0, 0.9)).Lead);
        }

        [Fact]
        public void Plan_IsRebuiltWhenTheTrajectoryGrows()
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
            Assert.True(plan.IsCurrentFor(traj, NoseUp));
            Assert.False(plan.IsCurrentFor(traj, -NoseUp));

            var seams = new GhostAttitudeSeams();
            GhostCoastRun open = seams.ResolveCoastRun(traj, NoseUp, 50.0, Segment(10.0, 100.0, 0.9), KerbinRadius, Periods);
            Assert.True(double.IsPositiveInfinity(open.EndUT));
            Assert.Equal(1, seams.CachedPlanCountForTesting);

            traj.TrackSections.Add(Absolute(EastboundFrames(100.0, -0.9)));
            traj.EndUTOverride = 102.0;
            logClock = 10.0;
            Assert.False(plan.IsCurrentFor(traj, NoseUp));
            GhostCoastRun closed = seams.ResolveCoastRun(traj, NoseUp, 50.0, Segment(10.0, 100.0, 0.9), KerbinRadius, Periods);
            Assert.Equal(100.0, closed.EndUT);
            Assert.Equal(-1, closed.Lead);
            Assert.Equal(1, seams.CachedPlanCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[GhostAttitude]") && l.Contains("Coast attitude plan rebuilt: rec=rec"));
        }

        [Fact]
        public void Plan_KeyIgnoresEndUT_ButSeesAGrowingLastSection()
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
            // EndUT is not part of the key (its Recording getter walks the lists every frame).
            traj.EndUTOverride = 5000.0;
            Assert.True(plan.IsCurrentFor(traj, NoseUp));
            // A frame appended to the last section's list, or a moved last end, is seen.
            TrackSection first = traj.TrackSections[0];
            var grown = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            var gplan = GhostCoastAttitudePlan.Build(grown, NoseUp, KerbinRadius, Periods);
            TrackSection last = grown.TrackSections[1];
            last.endUT = 120.0;
            grown.TrackSections[1] = last;
            Assert.False(gplan.IsCurrentFor(grown, NoseUp));
            var framesGrow = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)));
            var fplan = GhostCoastAttitudePlan.Build(framesGrow, NoseUp, KerbinRadius, Periods);
            framesGrow.TrackSections[0].frames.Add(Point(3.0, 0.03, first.frames[0].rotation, "Kerbin"));
            Assert.False(fplan.IsCurrentFor(framesGrow, NoseUp));
        }

        [Fact]
        public void PlanCache_RawAndReaimedOfOneRecording_Coexist()
        {
            // A re-aimed trajectory shares its recording's id; the same ghost reads both (the
            // re-aimed one for the transfer, the raw one for a continuation coast and the trace).
            var raw = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            var reaimed = new Parsek.Reaim.ReaimedTrajectory(raw, new List<OrbitSegment> { Segment(10.0, 400.0, -0.9) });
            Assert.Equal(raw.RecordingId, reaimed.RecordingId);
            var seams = new GhostAttitudeSeams();
            for (int i = 0; i < 6; i++)
            {
                GhostCoastRun a = seams.ResolveCoastRun(raw, NoseUp, 50.0, Segment(10.0, 100.0, 0.9), KerbinRadius, Periods);
                GhostCoastRun b = seams.ResolveCoastRun(reaimed, NoseUp, 50.0, Segment(10.0, 400.0, -0.9), KerbinRadius, Periods);
                Assert.Equal(1, a.Lead);
                Assert.Equal(-1, b.Lead);
            }
            Assert.Equal(2, seams.PlanBuildsForTesting);
            Assert.Equal(2, seams.CachedPlanCountForTesting);
            Assert.DoesNotContain(logLines, l => l.Contains("Coast attitude plan rebuilt"));
        }

        [Theory]
        [InlineData(40.0, 0.0, 95.0, 0.0)]   // two departure turns
        [InlineData(0.0, 40.0, 0.0, 95.0)]   // two arrival turns
        [InlineData(0.0, 0.0, 0.0, 95.0)]    // an unturned launch beside a turned one
        public void PlanCache_TwoLaunchesOfOneRecordingInFlight_KeepTheirOwnPlans(
            double departA, double arriveA, double departB, double arriveB)
        {
            var raw = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)));
            Parsek.Reaim.ReaimedTrajectory Launch(double depart, double arrive)
                => new Parsek.Reaim.ReaimedTrajectory(raw, new List<OrbitSegment> { Segment(10.0, 400.0, -0.9) },
                    null, arrive, "Duna", null, double.NaN, 10.0, depart);
            var seams = new GhostAttitudeSeams();
            for (int i = 0; i < 4; i++)
            {
                // The resolver hands out a new wrapper on every call.
                seams.ResolveCoastRun(Launch(departA, arriveA), NoseUp, 50.0, Segment(10.0, 400.0, -0.9), KerbinRadius, Periods);
                seams.ResolveCoastRun(Launch(departB, arriveB), NoseUp, 50.0, Segment(10.0, 400.0, -0.9), KerbinRadius, Periods);
            }
            Assert.Equal(2, seams.PlanBuildsForTesting);
        }

        // ---------------- rule 2a: inertial direction of motion ----------------

        /// <summary>
        /// Three equatorial frames from <paramref name="ut"/> at <paramref name="alt"/>, the
        /// body-fixed longitude stepping <paramref name="lonRateDegPerSec"/>, the nose (root +Y)
        /// turned <paramref name="noseAngleDeg"/> about +X: 90 is +Z, east at longitude 0
        /// (inertial prograde for an eastward orbit), -90 is west.
        /// </summary>
        private static List<TrajectoryPoint> EquatorialFrames(double ut, string body, double alt,
            double lonRateDegPerSec, float noseAngleDeg, double dt = 1.0)
        {
            Quaternion rot = TrajectoryMath.PureAngleAxis(noseAngleDeg, Vector3.right);
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 3; i++)
                frames.Add(new TrajectoryPoint
                {
                    ut = ut + i * dt,
                    latitude = 0.0,
                    longitude = i * dt * lonRateDegPerSec,
                    altitude = alt,
                    rotation = rot,
                    bodyName = body,
                });
            return frames;
        }

        private static double CircularRateDeg(double mu, double r) => Math.Sqrt(mu / (r * r * r)) * 180.0 / Math.PI;

        /// <summary>A coast on <paramref name="body"/> with no warp-in ofr, ended by <paramref name="end"/>.</summary>
        private static GhostCoastRun ResolveEndedBy(List<TrajectoryPoint> end, string body,
            Func<string, double> periods = null)
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)),
                Checkpoint(Segment(10.0, 100.0, double.NaN, body)), Absolute(end));
            return GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, periods ?? Periods)
                .Resolve(50.0, Segment(10.0, 100.0, double.NaN, body));
        }

        [Fact]
        public void NextRecorded_AboveSynchronousOrbit_ReadsInertialPrograde()
        {
            // Review repro: 5,000 km over Kerbin, above synchronous orbit (about 2,863 km), so the
            // body-fixed longitude runs backwards (orbit 8.12e-3 deg/s, surface 1.6706e-2 deg/s)
            // while the nose points east, inertial prograde. The chord alone read lead -1.
            var frames = EquatorialFrames(100.0, "Kerbin", 5000000.0, 8.12e-3 - 1.6706e-2, 90f);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(1, run.Lead);
            Assert.InRange(run.Cos, 0.99, 1.0001);

            // The same frames on a body that does not rotate are read as they are: backwards.
            GhostCoastRun still = ResolveEndedBy(frames, "Kerbin", name => double.PositiveInfinity);
            Assert.Equal(-1, still.Lead);
        }

        [Fact]
        public void NextRecorded_AboveSynchronousOrbit_RetrogradeNose_LeadsAgainst()
        {
            var frames = EquatorialFrames(100.0, "Kerbin", 5000000.0, 8.12e-3 - 1.6706e-2, -90f);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(-1, run.Lead);
            Assert.InRange(run.Cos, -1.0001, -0.99);
        }

        [Fact]
        public void NextRecorded_Heliocentric_ReadsInertialPrograde()
        {
            // A Sun orbit at Kerbin's distance: 3.9e-5 deg/s inertial against the Sun's spin of
            // 8.3e-4 deg/s, so the body-fixed longitude runs backwards about 20 times as fast.
            double r = 13599840256.0;
            double lonRate = CircularRateDeg(SunMu, r) - 360.0 / SunPeriod;
            Assert.True(lonRate < 0.0);
            var frames = EquatorialFrames(100.0, "Sun", r - SunRadius, lonRate, 90f, dt: 10.0);
            GhostCoastRun run = ResolveEndedBy(frames, "Sun");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(1, run.Lead);
            Assert.InRange(run.Cos, 0.99, 1.0001);
        }

        [Theory]
        [InlineData(90f, 1)]
        [InlineData(-90f, -1)]
        public void NextRecorded_LowKerbinOrbit_StillRight(float noseAngle, int expectedLead)
        {
            double lonRate = CircularRateDeg(KerbinMu, Radius + 80000.0) - 360.0 / KerbinPeriod;
            var frames = EquatorialFrames(100.0, "Kerbin", 80000.0, lonRate, noseAngle);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(expectedLead, run.Lead);
            Assert.InRange(Math.Abs(run.Cos), 0.99, 1.0001);
        }

        [Theory]
        [InlineData(90f, 1)]
        [InlineData(-90f, -1)]
        public void SpinSign_ASurfaceFixedPointMovesEast(float noseAngle, int expectedLead)
        {
            // Pins the spin sign. Stock, decompiled KSP 1.12.5 CelestialBody:
            // angularVelocity = Vector3d.down * (2 pi / rotationPeriod) and
            // getRFrmVel(p) = Vector3d.Cross(angularVelocity, p - position); Vessel:
            // srf_velocity = orbit.GetVel() - getRFrmVelOrbit(orbit), east = getRFrmVel(CoM).normalized.
            // So a point fixed to the surface (constant lat / lon) moves inertially toward
            // increasing longitude: at longitude 0 that is +Z body-local.
            var frames = EquatorialFrames(100.0, "Kerbin", 1000.0, 0.0, noseAngle);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(expectedLead, run.Lead);

            Vector3d p = GhostCoastAttitudePlan.BodyLocalPosition(0.0, 0.0, 0.0, Radius);
            Vector3d v = GhostCoastAttitudePlan.SurfaceFrameVelocity(p, 2.0 * Math.PI / KerbinPeriod);
            AssertVector(new Vector3d(0.0, 0.0, 2.0 * Math.PI / KerbinPeriod * Radius), v);
            // And the direction of increasing longitude at longitude 90 (+Z) is -X.
            Vector3d q = GhostCoastAttitudePlan.BodyLocalPosition(0.0, 90.0, 0.0, Radius);
            Assert.True(GhostCoastAttitudePlan.SurfaceFrameVelocity(q, 1.0).x < -0.99 * Radius);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(0.0)]
        [InlineData(-100.0)]
        [InlineData(double.NegativeInfinity)]
        public void NoUsableRotationPeriod_GivesNoNextRecorded(double period)
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)),
                Checkpoint(Segment(10.0, 100.0, 0.9)), Absolute(EastboundFrames(100.0, -0.9)));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, name => period)
                .Resolve(50.0, Segment(10.0, 100.0, 0.9));
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(1, run.Lead);
            Assert.True(run.HasPreTurn, "the pre-turn target does not need the direction");
            Assert.False(GhostCoastAttitudePlan.TryAngularRate(period, out _));
        }

        [Fact]
        public void AngularRate_PositiveInfinityIsANonRotatingBody()
        {
            Assert.True(GhostCoastAttitudePlan.TryAngularRate(double.PositiveInfinity, out double still));
            Assert.Equal(0.0, still);
            Assert.True(GhostCoastAttitudePlan.TryAngularRate(KerbinPeriod, out double kerbin));
            Assert.InRange(kerbin, 2.9156e-4, 2.9158e-4);
        }

        // ---------------- rule 2a: F1 from the next section ----------------

        /// <summary>F0's section: two frames 0.02 s apart (an older recording's post-warp section).</summary>
        private static List<TrajectoryPoint> ShortSection(double ut, double cos)
        {
            List<TrajectoryPoint> f = EastboundFrames(ut, cos);
            return new List<TrajectoryPoint> { f[0], Point(ut + 0.02, 0.0002, f[0].rotation, "Kerbin") };
        }

        private static List<TrajectoryPoint> Continuing(double ut, double cos, double lon0, string body = "Kerbin")
        {
            List<TrajectoryPoint> f = EastboundFrames(ut, cos, body);
            return new List<TrajectoryPoint>
            {
                Point(ut, lon0, f[0].rotation, body),
                Point(ut + 1.0, lon0 + 0.01, f[0].rotation, body),
            };
        }

        [Fact]
        public void NextRecorded_TakesF1FromTheNextAbsoluteSection()
        {
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(ShortSection(100.0, -0.9)), Absolute(Continuing(100.04, -0.9, 0.0004)));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods)
                .Resolve(50.0, Segment(10.0, 100.0, 0.9));
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(-1, run.Lead);
            Assert.InRange(run.Cos, -0.91, -0.89);
            Assert.Equal(100.0, run.EndUT);
        }

        [Fact]
        public void NextRecorded_NextSection_NotAcrossACoast_ARelativeStretch_OrALongGap()
        {
            // An orbit segment between: the chord would cross a coast.
            var coastBetween = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(ShortSection(100.0, -0.9)), Checkpoint(Segment(100.02, 102.0, 0.9)),
                Absolute(Continuing(102.0, -0.9, 0.02)));
            // A Relative stretch between.
            var relativeBetween = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(ShortSection(100.0, -0.9)), Relative(Continuing(100.04, -0.9, 0.0004)),
                Absolute(Continuing(101.5, -0.9, 0.015)));
            // The next frame is more than 5 s on.
            var longGap = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(ShortSection(100.0, -0.9)), Absolute(Continuing(105.1, -0.9, 0.051)));
            // The next section is on another body.
            var otherBody = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(Segment(10.0, 100.0, 0.9)),
                Absolute(ShortSection(100.0, -0.9)), Absolute(Continuing(100.04, -0.9, 0.0004, "Mun")));
            foreach (MockTrajectory traj in new[] { coastBetween, relativeBetween, longGap, otherBody })
            {
                GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods)
                    .Resolve(50.0, Segment(10.0, 100.0, 0.9));
                Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
                Assert.Equal(1, run.Lead);
                Assert.True(run.HasPreTurn);
            }
        }

        // ---------------- the recorded roll about the velocity line ----------------

        private static Vector3 V3(Vector3d v) => new Vector3((float)v.x, (float)v.y, (float)v.z);

        /// <summary>
        /// The recorded attitude of an equatorial eastbound frame: the nose (root +Y) turned
        /// <paramref name="pitchDeg"/> about +X (90: east, -90: west), then rolled
        /// <paramref name="rollAboutEastDeg"/> about body-local +Z (east at longitude 0).
        /// </summary>
        private static Quaternion RolledRot(float pitchDeg, float rollAboutEastDeg)
            => TrajectoryMath.PureMultiply(
                TrajectoryMath.PureAngleAxis(rollAboutEastDeg, Vector3.forward),
                TrajectoryMath.PureAngleAxis(pitchDeg, Vector3.right));

        private static List<TrajectoryPoint> WithRotation(List<TrajectoryPoint> frames, Quaternion rot)
        {
            for (int i = 0; i < frames.Count; i++)
            {
                TrajectoryPoint p = frames[i];
                p.rotation = rot;
                frames[i] = p;
            }
            return frames;
        }

        /// <summary>
        /// The aligned attitude at F0 in body-local axes, decoded as the positioner does
        /// (<c>LookRotation(V, R) * ofr</c>) with V the inertial velocity rule 2a reads (chord plus
        /// spin) and R the radial at F0; <paramref name="rolled"/> false is the roll-0 attitude
        /// the build before this change showed.
        /// </summary>
        private static Quaternion AlignedAtF0(List<TrajectoryPoint> frames, GhostCoastRun run, Vector3 nose,
            double radius, double period, bool rolled = true)
        {
            TrajectoryPoint f0 = frames[0], f1 = frames[1];
            Vector3d p0 = GhostCoastAttitudePlan.BodyLocalPosition(f0.latitude, f0.longitude, f0.altitude, radius);
            Vector3d p1 = GhostCoastAttitudePlan.BodyLocalPosition(f1.latitude, f1.longitude, f1.altitude, radius);
            Assert.True(GhostCoastAttitudePlan.TryAngularRate(period, out double omega));
            Vector3d v = (p1 - p0) / (f1.ut - f0.ut) + GhostCoastAttitudePlan.SurfaceFrameVelocity((p0 + p1) * 0.5, omega);
            Quaternion orbitalFrame = TrajectoryMath.PureLookRotation(V3(v), V3(p0));
            Quaternion signed = GhostAttitudeAxes.ComputeAlignedFrameRotation(run.Lead < 0 ? -nose : nose);
            Quaternion ofr = rolled ? GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(signed, run.RollDeg) : signed;
            return TrajectoryMath.PureMultiply(orbitalFrame, ofr);
        }

        private static float WrapDeg(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return Math.Abs(a);
        }

        [Fact]
        public void RollDegrees_SignConvention()
        {
            // Orbital frame LookRotation(V, R): +z velocity, +y radial-out, +x Cross(radial, velocity).
            Assert.Equal(0.0, GhostAttitudeAxes.RollDegrees(new Vector3(0f, 1f, 0f)), 6);
            Assert.Equal(90.0, GhostAttitudeAxes.RollDegrees(new Vector3(1f, 0f, 0f)), 6);
            Assert.Equal(-90.0, GhostAttitudeAxes.RollDegrees(new Vector3(-1f, 0f, 0f)), 6);
            Assert.Equal(180.0, Math.Abs(GhostAttitudeAxes.RollDegrees(new Vector3(0f, -1f, 0f))), 6);
            // A top on the line itself says nothing about the roll.
            Assert.Equal(0.0, GhostAttitudeAxes.RollDegrees(new Vector3(0.01f, 0f, 1f)));
            Assert.Equal(0.0, GhostAttitudeAxes.RollDegrees(new Vector3(float.NaN, 0f, 0f)));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(-1)]
        public void ComposeRolled_PutsTheTopWhereTheRollSays_ForBothEnds(int lead)
        {
            Vector3 nose = new Vector3(0.2f, 0.9f, -0.3f).normalized;
            Vector3 top = GhostAttitudeAxes.ResolveTopReference(nose);
            Quaternion signed = GhostAttitudeAxes.ComputeAlignedFrameRotation(lead < 0 ? -nose : nose);
            foreach (double roll in new[] { 90.0, -40.0, 135.0 })
            {
                Quaternion ofr = GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(signed, roll);
                Vector3 n = TrajectoryMath.PureRotateVector(ofr, nose);
                Vector3 t = TrajectoryMath.PureRotateVector(ofr, top);
                Assert.True((n - new Vector3(0f, 0f, lead)).magnitude < 1e-4f, "nose " + n);
                Assert.True(Math.Abs(t.z) < 1e-4f, "top off the plane " + t);
                Assert.Equal(roll, GhostAttitudeAxes.RollDegrees(t), 2);
            }
        }

        [Fact]
        public void ComposeRolled_ZeroRoll_IsTheSignedRotationUnchanged()
        {
            // The default source keeps today's attitude bit for bit.
            Quaternion signed = GhostAttitudeAxes.ComputeAlignedFrameRotation(new Vector3(0.3f, 0.8f, 0.1f));
            Assert.Equal(signed, GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(signed, 0.0));
            Assert.Equal(signed, GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(signed, double.NaN));
        }

        [Theory]
        [InlineData(90f, 0f)]
        [InlineData(90f, 37f)]
        [InlineData(90f, 140f)]
        [InlineData(90f, -110f)]
        [InlineData(-90f, 0f)]
        [InlineData(-90f, 65f)]
        [InlineData(-90f, -150f)]
        public void NextRecorded_OnTheLineWithAnyRoll_PreTurnJumpIsAboutZero(float pitch, float roll)
        {
            // Low Kerbin orbit, nose exactly along (90) or against (-90) the east line with a roll
            // about it: the aligned target now carries the recorded roll, so the pre-turn has
            // nothing left to turn. The roll-0 attitude of the build before was off by the roll
            // difference from top-to-radial-out (GA-2's first flight read 114.4 deg here).
            double lonRate = CircularRateDeg(KerbinMu, Radius + 80000.0) - 360.0 / KerbinPeriod;
            Quaternion rec = RolledRot(pitch, roll);
            var frames = WithRotation(EquatorialFrames(100.0, "Kerbin", 80000.0, lonRate, pitch), rec);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(GhostCoastLeadSource.NextRecorded, run.Source);
            Assert.Equal(pitch > 0f ? 1 : -1, run.Lead);

            float jump = Angle(AlignedAtF0(frames, run, NoseUp, Radius, KerbinPeriod), rec);
            Assert.True(jump < 0.2f, "pre-turn jump " + jump);

            // The roll-0 attitude: the top (north after the pitch) goes to radial-out (+X), which
            // a roll about east of -90 (lead +1) or +90 (lead -1) reaches.
            float old = Angle(AlignedAtF0(frames, run, NoseUp, Radius, KerbinPeriod, rolled: false), rec);
            float expectedOld = WrapDeg(roll - (pitch > 0f ? -90f : 90f));
            Assert.InRange(old, expectedOld - 0.3f, expectedOld + 0.3f);
        }

        [Theory]
        [InlineData(1, "pitch")]
        [InlineData(1, "yaw")]
        [InlineData(-1, "pitch")]
        [InlineData(-1, "yaw")]
        public void NextRecorded_OffTheLine_PreTurnCoversThePointingResidueOnly(int lead, string axis)
        {
            // 20 deg off the line, rolled 50 deg: the pre-turn turns about 20 deg, not the roll.
            double lonRate = CircularRateDeg(KerbinMu, Radius + 80000.0) - 360.0 / KerbinPeriod;
            Quaternion onLine = RolledRot(lead * 90f, 50f);
            // Pitch: about the top reference's own image (the nose leaves the line toward or from
            // the top); yaw: about the axis perpendicular to nose and top.
            Vector3 topNow = TrajectoryMath.PureRotateVector(onLine, GhostAttitudeAxes.ResolveTopReference(NoseUp));
            Vector3 noseNow = TrajectoryMath.PureRotateVector(onLine, NoseUp);
            Vector3 about = axis == "pitch" ? Vector3.Cross(noseNow, topNow) : topNow;
            Quaternion rec = TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis(20f, about), onLine);
            var frames = WithRotation(EquatorialFrames(100.0, "Kerbin", 80000.0, lonRate, lead * 90f), rec);
            GhostCoastRun run = ResolveEndedBy(frames, "Kerbin");
            Assert.Equal(lead, run.Lead);
            float jump = Angle(AlignedAtF0(frames, run, NoseUp, Radius, KerbinPeriod), rec);
            Assert.InRange(jump, 19.5f, 20.5f);
        }

        [Theory]
        [InlineData(90f, 25f)]
        [InlineData(-90f, -120f)]
        [InlineData(64.16f, 70f)]
        public void WarpIn_RollComesFromTheRunsFirstOfr(float pitch, float roll)
        {
            // No frame after the run: the lead and the roll both come from the warp-in ofr.
            var seg = new OrbitSegment
            {
                startUT = 10.0, endUT = 100.0, semiMajorAxis = 700000.0, bodyName = "Kerbin",
                orbitalFrameRotation = RolledRot(pitch, roll),
            };
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(seg));
            GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods).Resolve(50.0, seg);
            Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
            Assert.Equal(pitch > 0f ? 1 : -1, run.Lead);
            // The pitch about +X leaves the top (vessel -Z) in the y-z plane, on the +y side for
            // a positive pitch and at -y for -90; the roll about +z then reads -roll, or
            // 180 - roll for the reversed nose.
            double expected = pitch > 0f ? -roll : 180.0 - roll;
            Assert.Equal(0.0, WrapDeg((float)(run.RollDeg - expected)), 2);

            Quaternion aligned = GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(
                GhostAttitudeAxes.ComputeAlignedFrameRotation(run.Lead < 0 ? -NoseUp : NoseUp), run.RollDeg);
            float jump = Angle(aligned, seg.orbitalFrameRotation);
            // On the line the aligned ofr is the recorded one; 26 deg off it, only the pointing.
            Assert.InRange(jump, Math.Abs(pitch) > 89f ? 0f : 25.3f, Math.Abs(pitch) > 89f ? 0.05f : 26.3f);
        }

        [Fact]
        public void Roll_IsPerRun_AcrossAnSoiChangeInsideIt()
        {
            // Kerbin then Mun inside one coast, ended by a frame on the Mun: both placements read
            // the run's one roll (and one lead).
            const double munRadius = 200000.0;
            double lonRate = CircularRateDeg(6.5138398e10, munRadius + 20000.0) - 360.0 / 138984.38;
            Quaternion rec = RolledRot(-90f, 33f);
            var end = WithRotation(EquatorialFrames(100.0, "Mun", 20000.0, lonRate, -90f), rec);
            var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)),
                Checkpoint(Segment(10.0, 60.0, 0.9), Segment(60.0, 100.0, 0.9, "Mun")), Absolute(end));
            var plan = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods);
            GhostCoastRun onKerbin = plan.Resolve(30.0, Segment(10.0, 60.0, 0.9));
            GhostCoastRun onMun = plan.Resolve(80.0, Segment(60.0, 100.0, 0.9, "Mun"));
            Assert.Equal(GhostCoastLeadSource.NextRecorded, onMun.Source);
            Assert.Equal(-1, onMun.Lead);
            Assert.Equal(onMun.RollDeg, onKerbin.RollDeg);
            Assert.Equal(onMun.Lead, onKerbin.Lead);
            float jump = Angle(AlignedAtF0(end, onMun, NoseUp, munRadius, 138984.38), rec);
            Assert.True(jump < 0.2f, "pre-turn jump on the Mun " + jump);
        }

        [Fact]
        public void RunEndOnAnotherBody_OrRelative_RollFallsBackWithTheLead()
        {
            // The end frame cannot be read (another body, a Relative stretch): the lead and the
            // roll come from the warp-in ofr; with none, from the last frame before the run.
            var seg = new OrbitSegment
            {
                startUT = 10.0, endUT = 100.0, semiMajorAxis = 700000.0, bodyName = "Kerbin",
                orbitalFrameRotation = RolledRot(90f, 40f),
            };
            Quaternion rec = RolledRot(-90f, 10f);
            var mun = WithRotation(EquatorialFrames(100.0, "Mun", 20000.0, 0.01, -90f), rec);
            var kerbin = WithRotation(EquatorialFrames(100.0, "Kerbin", 80000.0, 0.05, -90f), rec);
            foreach (TrackSection end in new[] { Absolute(mun), Relative(kerbin) })
            {
                var traj = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(seg), end);
                GhostCoastRun run = GhostCoastAttitudePlan.Build(traj, NoseUp, KerbinRadius, Periods).Resolve(50.0, seg);
                Assert.Equal(GhostCoastLeadSource.WarpIn, run.Source);
                Assert.Equal(-40.0, run.RollDeg, 2);

                var bare = seg;
                bare.orbitalFrameRotation = default(Quaternion);
                var traj0 = Traj("rec", Absolute(EastboundFrames(0.0, 1.0)), Checkpoint(bare), end);
                GhostCoastRun run0 = GhostCoastAttitudePlan.Build(traj0, NoseUp, KerbinRadius, Periods).Resolve(50.0, bare);
                Assert.Equal(GhostCoastLeadSource.LastRecorded, run0.Source);
                Assert.Equal(1, run0.Lead);
            }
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
        [InlineData(14.9, 10f, true)]
        [InlineData(15.1, 10f, false)]
        [InlineData(4.0, 2f, false)]
        [InlineData(-0.1, 1f, false)]
        [InlineData(double.PositiveInfinity, 1f, false)]
        public void PreTurnStart_IsMaxOfThreeSecondsAndOnePointFiveRealSecondsOfWarp(double remaining, float rate, bool expected)
        {
            Assert.Equal(expected, GhostAttitudeSeams.ShouldStartPreTurn(remaining, rate, 10000.0));
        }

        [Theory]
        [InlineData(1f, 1000.0, 3.0)]
        [InlineData(10f, 1000.0, 15.0)]
        [InlineData(30f, 1000.0, 45.0)]
        [InlineData(50f, 1000.0, 60.0)]
        [InlineData(100000f, 1000.0, 60.0)]
        [InlineData(100000f, double.PositiveInfinity, 60.0)]
        [InlineData(100f, double.NaN, 60.0)]
        [InlineData(10f, 40.0, 10.0)]
        [InlineData(10f, 8.0, 3.0)]
        [InlineData(1f, 2.0, 3.0)]
        public void PreTurnWindow_IsCappedAtSixtyGameSecondsAndAQuarterOfTheRun(float rate, double runLength, double expected)
        {
            Assert.Equal(expected, GhostAttitudeSeams.PreTurnWindowGameSeconds(rate, runLength), 6);
        }

        [Fact]
        public void PreTurn_HighWarp_StartsAtTheCapNotAtOnePointFiveRealSeconds()
        {
            var seams = new GhostAttitudeSeams();
            GhostCoastPlacement coast = Coast(0.0, 10000.0, 1, 10.0);
            int frame = 0;
            float rt = 0f;
            // At 100x the uncapped window is 150 s; capped it is 60 s.
            PlayAligned(seams, ref frame, ref rt, 9850.0, 9, coast, rate: 100f, utStep: 10.0);
            Assert.DoesNotContain(logLines, l => l.Contains("Attitude pre-turn: rec=recA"));
            PlayAligned(seams, ref frame, ref rt, 9940.0, 1, coast, rate: 100f, utStep: 10.0);
            Assert.Contains(logLines, l => l.Contains("Attitude pre-turn: rec=recA runEnd=10000.0 remainingGame=60.0 rate=100"));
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
            // At 30x the turn starts 45 s out.
            PlayAligned(seams, ref frame, ref rt, 9950.0, 5, coast, rate: 30f, utStep: 5.0);
            Assert.Contains(logLines, l => l.Contains("Attitude pre-turn: rec=recA") && l.Contains("remainingGame=45.0 rate=30"));
            // Then warp drops to 1x with 30 s left: the turn keeps going forward.
            List<Quaternion> after = PlayAligned(seams, ref frame, ref rt, 9970.1, 20, coast, rate: 1f);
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
        [InlineData("roll")]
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
            if (what == "roll") b.Run.RollDeg = 30.0;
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
            Assert.Contains("Coast attitude: rec=recA run=[2.0,100.0] lead=engines-ahead source=next-recorded cos=-0.90 rollDeg=0.0", line);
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
