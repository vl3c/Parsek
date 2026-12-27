using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The launch side of a re-aim window (todo REAIM-LOOP-CLIMB-NOT-IN-WINDOW): a window's own surface
    /// is orbit segments only, so on a mission recorded in one piece every loop but the first lost its
    /// climb from the pad (the ghost stayed hidden until the first recorded orbit) and stood still over
    /// the burns between two parking orbits. There the window is drawn from the recording.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimRecordedLaunchTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public ReaimRecordedLaunchTests() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekFlight.PlaybackBodiesForTesting = null;
            TestBodyRegistry.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        private static void InstallBodies()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12), ("Mun", 200000.0, 6.5138398e10));
            var bodies = new List<CelestialBody>();
            foreach (string name in new[] { "Kerbin", "Mun" })
                bodies.Add(MakeUsable(name));
            ParsekFlight.PlaybackBodiesForTesting = bodies;
        }

        private static CelestialBody MakeUsable(string name)
        {
            TestBodyRegistry.ResolveBodyByName(name, out CelestialBody body);
            object frame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1),
            };
            typeof(CelestialBody).GetField("BodyFrame").SetValue(body, frame);
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(body, new IntPtr(1));
            return body;
        }

        // The window's own surface as the resolver hands it to the flight engine; the re-aimed Sun leg
        // stands in for a solve.
        private static IPlaybackTrajectory Window(OrbitArrivalTurnFixtureTests.LoadedUnit u, Recording rec, long window)
        {
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan plan,
                    ReaimWindowPlanner.ReaimWindowSchedule schedule, long w, out double shift) =>
                {
                    shift = 0.0;
                    return segs.ToList();
                };
            IPlaybackTrajectory traj = r.ResolveForFrame(
                u.Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, u.Plan, u.Schedule,
                window, out long _);
            Assert.True(ReaimedTrajectory.IsReaimWindow(traj));
            return traj;
        }

        private static bool OnSegment(Recording rec, double ut)
            => TrajectoryMath.FindOrbitSegmentIndex(rec.OrbitSegments, ut) >= 0;

        // Loop 2, from the pad to the SOI exit: on every UT no orbit covers, the window is where the
        // recording is, and it is on from the recording's first sample.
        [Theory]
        [InlineData("dres-orbit-recorded", 198.5)]
        [InlineData("eeloo-orbit-recorded", 198.6)]
        [InlineData("eve-orbit-recorded", 152.6)]
        [InlineData("jool-orbit-recorded", 198.5)]
        [InlineData("moho-orbit-recorded", 198.5)]
        [InlineData("duna-direct-recorded", 188.3)]
        public void ALaterLoop_FliesTheClimbAndTheLaunchBurns_AsRecorded(string fixture, double firstOrbitSeconds)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            Recording rec = u.Committed[u.TransferMemberIndex];
            InstallBodies();
            IPlaybackTrajectory window = Window(u, rec, 1);
            Assert.Equal(firstOrbitSeconds, rec.OrbitSegments[0].startUT - rec.StartUT, 1);

            // 60 s after liftoff the engine must not hide the member.
            Assert.Equal(PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec),
                PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(window));

            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            int read = 0;
            foreach (TrackSection section in rec.TrackSections)
            {
                if (section.referenceFrame != ReferenceFrame.Absolute || section.startUT >= u.Plan.RecordedSoiExitUT)
                    continue;
                foreach (double f in new[] { 0.0, 0.31, 0.5, 0.97 })
                {
                    double ut = section.startUT + f * (section.endUT - section.startUT);
                    if (OnSegment(rec, ut))
                        continue;
                    string at = string.Format(IC, "{0} +{1:F2} exit=+{2:F2} body={3} src={4}", fixture,
                        ut - rec.StartUT, u.Plan.RecordedSoiExitUT - rec.StartUT, section.frames[0].bodyName, section.source);
                    Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, null, ut, out Vector3d recorded), at);
                    Assert.True(positioner.TryResolvePlaybackWorldPosition(0, window, null, ut, out Vector3d drawn), at);
                    Assert.True(recorded.x == drawn.x && recorded.y == drawn.y && recorded.z == drawn.z, at);
                    read++;
                }
            }
            Assert.True(read > 40, "read " + read);
        }

        // A stretch the ship coasted through under physics leaves the orbit unchanged, and the window's
        // assembly joins the two pieces of that orbit (CoalesceSameOrbitFragments): the ghost stays on
        // the joined orbit there, as far from the samples as the recorded seam. Only a burn leaves a
        // hole for the recording. Lane LH-2 reads its log lines by these spans.
        [Theory]
        [InlineData(1087.176, 1242.296, false)]        // coast under physics, no engine
        [InlineData(1684.154, 1716.054, true)]         // the burn that raises the orbit
        [InlineData(8446976.387, 8446995.407, false)]  // coast after the cut
        [InlineData(8447573.467, 8447964.0, true)]     // the transfer burn
        public void ASampledCoastOnOneOrbit_StaysOnTheWindowsOrbit_AndABurnIsDrawnFromTheRecording(
            double startUT, double endUT, bool fromRecording)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("dres-orbit-recorded");
            Recording rec = u.Committed[u.TransferMemberIndex];
            OrbitSegment sunLeg = rec.OrbitSegments.First(s => s.bodyName == u.Plan.CommonAncestor);
            List<OrbitSegment> segments = ReaimSegmentAssembler.ReplaceHeliocentricLeg(
                rec.OrbitSegments, sunLeg, u.Plan.CommonAncestor, u.Plan.RecordedDepartureUT,
                u.Plan.RecordedArrivalUT, double.NaN, double.NaN);
            var window = new ReaimedTrajectory(rec, segments, null, 0.0, null, null,
                u.Plan.RecordedArrivalUT, u.Plan.RecordedSoiExitUT);

            List<TrajectoryPoint> samples = ReaimLaunchPieceTests.BodyFixedSamples(rec)
                .Where(p => p.ut >= startUT - 0.001 && p.ut <= endUT - 0.001).ToList();
            Assert.True(samples.Count > 60, "samples " + samples.Count);
            foreach (TrajectoryPoint p in samples)
            {
                Assert.Same(fromRecording ? (IPlaybackTrajectory)rec : window,
                    ReaimedTrajectory.DrawnSourceAt(window, p.ut));
                if (fromRecording)
                    continue;
                OrbitSegment conic = segments.Single(s => p.ut >= s.startUT && p.ut < s.endUT);
                Vector3d sample = GhostCoastAttitudePlan.BodyLocalPosition(
                    p.latitude, p.longitude, p.altitude, ReaimLaunchPieceTests.Kerbin.Radius);
                Assert.InRange((ReaimLaunchPieceTests.Over(conic, p.ut, p.ut) - sample).magnitude, 0.0, 13.0);
            }
        }

        // Past the SOI exit nothing is borrowed: the recorded Sun leg is aimed at where the target was.
        [Theory]
        [InlineData("dres-orbit-recorded")]
        [InlineData("duna-direct-recorded")]
        public void PastTheSoiExit_NothingIsBorrowed(string fixture)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            Recording rec = u.Committed[u.TransferMemberIndex];
            IPlaybackTrajectory window = Window(u, rec, 1);
            double exit = u.Plan.RecordedSoiExitUT;
            for (double ut = exit; ut < rec.EndUT; ut += (rec.EndUT - exit) / 500.0)
                Assert.Same(window, ReaimedTrajectory.DrawnSourceAt(window, ut));
            Assert.All(ReaimedTrajectory.SampledSectionsOf(window), s =>
            {
                Assert.True(s.startUT < exit);
                Assert.NotEqual(ReferenceFrame.OrbitalCheckpoint, s.referenceFrame);
            });
            // The window's own lists stay empty: the turn-back unwrap and the map chain read that.
            Assert.Empty(window.Points);
            Assert.Empty(window.TrackSections);
        }

        private static ReaimedTrajectory Synthetic(double exitUT, double turnDeg, double recordedStartUT = 100.0)
        {
            var rec = new Recording
            {
                RecordingId = "launch-side",
                ExplicitStartUT = recordedStartUT,
                ExplicitEndUT = 1000.0,
                TrackSections = new List<TrackSection>
                {
                    Section(ReferenceFrame.Absolute, 100, 200),
                    Section(ReferenceFrame.OrbitalCheckpoint, 200, 260),
                    Section(ReferenceFrame.Absolute, 300, 340),
                    Section(ReferenceFrame.Absolute, 900, 950),
                }.Where(section => section.startUT >= recordedStartUT).ToList(),
            };
            var segments = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 260, endUT = 300, bodyName = "Kerbin", semiMajorAxis = 7e5 },
                new OrbitSegment { startUT = 340, endUT = 800, bodyName = "Kerbin", semiMajorAxis = 7e5 },
            };
            return new ReaimedTrajectory(rec, segments, null, 0.0, null, null, double.NaN, exitUT, turnDeg);
        }

        private static TrackSection Section(ReferenceFrame frame, double start, double end)
            => new TrackSection
            {
                referenceFrame = frame, startUT = start, endUT = end,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = end, bodyName = "Kerbin" },
                },
            };

        [Theory]
        [InlineData(150.0, 0.0, true)]    // the climb
        [InlineData(230.0, 0.0, true)]    // a checkpoint no window segment covers, launch not turned
        [InlineData(230.0, 30.0, false)]  // the same on a turned launch: the recording's conic is 30 deg off
        [InlineData(150.0, 30.0, true)]   // body-fixed samples are on the turned path as they stand
        [InlineData(320.0, 30.0, true)]   // the burn between two orbits
        [InlineData(280.0, 0.0, false)]   // the window's own orbit
        [InlineData(300.0, 0.0, true)]    // a segment's end belongs to what follows it
        [InlineData(500.0, 0.0, false)]   // past the exit at 400
        public void TheRecordingIsDrawn_OnlyWhereNoWindowOrbitIs_AndOnlyBeforeTheExit(
            double ut, double turnDeg, bool recorded)
        {
            ReaimedTrajectory window = Synthetic(400.0, turnDeg);
            IPlaybackTrajectory drawn = ReaimedTrajectory.DrawnSourceAt(window, ut);
            Assert.Same(recorded ? window.Inner : window, drawn);
        }

        // A window with no launch side (the recording starts past the exit, or the caller names no
        // exit) starts at its first segment, as before.
        [Theory]
        [InlineData(400.0, 500.0)]
        [InlineData(double.NaN, 100.0)]
        public void AWindowWithNoLaunchSide_StartsAtItsFirstOrbit(double exitUT, double recordedStartUT)
        {
            ReaimedTrajectory window = Synthetic(exitUT, 0.0, recordedStartUT);
            Assert.Equal(260.0, window.StartUT);
            Assert.False(((IBorrowedPayloadStart)window).TryGetBorrowedPayloadStartUT(out _));
            Assert.Same(window, ReaimedTrajectory.DrawnSourceAt(window, 150.0));
            Assert.Same(window.TrackSections, ReaimedTrajectory.SampledSectionsOf(window));
        }

        // catches: a ship that is gone beside its station because its way in did not turn; and one drawn from a recording
        // whose arrival the window flies at another time (no body named), or on the way round the Sun.
        [Theory]
        [InlineData("Duna", null, "Duna", 950.0, true)]
        [InlineData(null, "Sun", "Duna", 950.0, true)]
        [InlineData(null, "Sun", "Ike", 950.0, true)]
        [InlineData(null, "Sun", "Sun", 950.0, false)]
        [InlineData(null, null, "Duna", 950.0, false)]
        [InlineData(null, "Sun", "Duna", 850.0, false)]   // on the window's own orbit
        public void BesideAVesselAfterTheArrival_TheRecordingIsDrawn(string planet, string allBut, string body, double ut, bool recorded)
        {
            TrackSection beside = Section(ReferenceFrame.Relative, 900, 1000);
            beside.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 900, bodyName = body }, new TrajectoryPoint { ut = 1000, bodyName = body },
            };
            var rec = new Recording
            {
                RecordingId = "beside", ExplicitStartUT = 100.0, ExplicitEndUT = 1000.0, TrackSections = new List<TrackSection> { beside },
            };
            var segments = new List<OrbitSegment> { new OrbitSegment { startUT = 800, endUT = 900, bodyName = "Duna", semiMajorAxis = 7e5 } };
            var window = new ReaimedTrajectory(rec, segments, null, 0.0, null, new TurnedBodies(planet, null) { AllBut = allBut }, 800.0);
            Assert.Same(recorded ? rec : (IPlaybackTrajectory)window, ReaimedTrajectory.DrawnSourceAt(window, ut));
        }

        [Fact]
        public void TheRecordedLaunchDraw_IsLoggedWithItsLoopAndSection()
        {
            ReaimedTrajectory window = Synthetic(400.0, 0.0);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.LogRecordedLaunchDraw(window.Inner, new GhostPlaybackState { loopCycleIndex = 3 }, 150.0);
            Assert.Contains(lines, l => l.Contains("[Reaim]")
                && l.Contains("re-aim ghost drawn on its recorded launch: rec=launch-side cycle=3")
                && l.Contains("sinceStart=50.0s"));
        }
    }
}
