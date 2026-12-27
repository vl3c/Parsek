using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Where a recording goes over from its samples to an orbit, the ghost goes on where it was: no step aside, and no
    /// stop. A stage dropped over Kerbin, its samples 3 m off the orbit that was predicted for it.
    /// </summary>
    [Collection("Sequential")]
    public class GhostJointStepTests : IDisposable
    {
        private const double LastUT = 27700407.0, OffMetres = 3.0;

        private readonly LoopWorld world = LoopWorld.Stock();

        public GhostJointStepTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            ParsekFlight.AngleAxisOverrideForTesting = TrajectoryMath.PureAngleAxis;
        }

        public void Dispose()
        {
            ParsekFlight.LookRotationOverrideForTesting = null;
            ParsekFlight.AngleAxisOverrideForTesting = null;
            world.Dispose();
            ParsekLog.ResetTestOverrides();
        }

        private static OrbitSegment Fall(double fromUT, bool predicted = true) => new OrbitSegment
        {
            bodyName = "Kerbin", startUT = fromUT, endUT = LastUT + 600.0, epoch = LastUT, semiMajorAxis = 560000.0, eccentricity = 0.2,
            inclination = 1.0, meanAnomalyAtEpoch = 2.6, isPredicted = predicted,
        };

        // A place on the orbit at its own time, as the recorder writes it: over the ground.
        private TrajectoryPoint Sample(OrbitSegment on, double ut, double above = 0.0)
        {
            world.StandAt(ut, on.bodyName);
            CelestialBody body = world[on.bodyName];
            Vector3d at = world.OrbitPos(on, ut).xzy + body.position;
            Vector3d up = (at - body.position).normalized;
            at += up * above;
            return new TrajectoryPoint
            {
                ut = ut, bodyName = on.bodyName, rotation = Quaternion.identity,
                latitude = body.GetLatitude(at), longitude = body.GetLongitude(at), altitude = (at - body.position).magnitude - body.Radius,
            };
        }

        private Recording Stage(bool besideItsParent, double tailFromUT)
        {
            OrbitSegment tail = Fall(tailFromUT);
            List<TrajectoryPoint> own = Enumerable.Range(0, 5).Select(k => Sample(tail, LastUT - 2.0 + 0.5 * k, OffMetres)).ToList();
            var rec = new Recording { RecordingId = "stage", VesselName = "Stage", IsDebris = true, TreeId = "t", Points = own.ToList() };
            var section = new TrackSection
            {
                referenceFrame = besideItsParent ? ReferenceFrame.Relative : ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = own[0].ut, endUT = LastUT, frames = own, checkpoints = new List<OrbitSegment>(),
            };
            if (besideItsParent)
            {
                rec.ParentAnchorRecordingId = section.anchorRecordingId = "ship";
                section.bodyFixedFrames = own;
                section.frames = own.Select(p => new TrajectoryPoint { ut = p.ut, bodyName = p.bodyName, rotation = p.rotation, latitude = 40.0 }).ToList();
            }
            rec.TrackSections = new List<TrackSection> { section };
            rec.OrbitSegments = new List<OrbitSegment> { tail };
            return rec;
        }

        // How far from its predicted orbit the ghost is drawn, the world standing at the launch the replay is of.
        private double OffItsOrbit(ParsekFlightGhostPositioner positioner, Recording rec, double ut, double launchedLater = 0.0)
        {
            world.StandAt(ut + launchedLater, "Kerbin");
            var state = new GhostPlaybackState();
            if (launchedLater != 0.0)
            {
                var bodies = new LoopTurnBackBodies(new HashSet<string>(), new[] { "stage", "ship" }, null);
                bodies.SetDrawnWith(new Dictionary<string, LoopTurnBackBodies> { ["stage"] = bodies, ["ship"] = bodies });
                GhostPlaybackLogic.StampLoopTurnBack(state, bodies, ut + launchedLater);
            }
            Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, state, ut, out Vector3d at));
            return (at - world["Kerbin"].position - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude;
        }

        private static double Fading(double ut) => OffMetres * GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(LastUT, ut, 5.0);

        // catches: the last sample placed over the ground of the frame that asks first and not of its own time (GHOST-STAGE-STEPS-
        // ASIDE-AT-ITS-LAST-POINT: the game wrote 19.50 m at 0.111 s and 45.04 m at 0.256 s for one stage).
        [Theory]
        [InlineData(false, 0.111)]
        [InlineData(false, 0.256)]
        [InlineData(true, 0.111)]
        [InlineData(true, 0.256)]
        [InlineData(true, 3.0)]
        public void WhereItsPredictedOrbitBegins_ADroppedStageGoesOnFromItsLastSample(bool besideItsParent, double firstDrawnAfter)
        {
            Recording rec = Stage(besideItsParent, LastUT);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double after in new[] { firstDrawnAfter, firstDrawnAfter + 0.7, 4.9 })
                Assert.InRange(OffItsOrbit(positioner, rec, LastUT + after), 0.0, Fading(LastUT + after) + 0.05);
        }

        // Each launch of a loop drawn in space stands over other ground, and a launch does not take what the one before measured.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void InALoop_EveryLaunchGoesOnFromItsLastSample(bool besideItsParent)
        {
            Recording rec = Stage(besideItsParent, LastUT);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double later in new[] { 5000.0, 11234.5 })
                Assert.InRange(OffItsOrbit(positioner, rec, LastUT + 0.256, later), 0.0, Fading(LastUT + 0.256) + 0.05);
        }

        // The predicted orbit begins 8 s after the last sample and is flown back to it.
        [Fact]
        public void AcrossAShortWaitForTheOrbit_ItGoesOnToo()
        {
            Recording rec = Stage(true, LastUT + 8.0);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            Assert.InRange(OffItsOrbit(positioner, rec, LastUT + 0.256), 0.0, OffMetres + 0.05);
        }

        [Theory]
        [InlineData(0.111)]
        [InlineData(0.256)]
        public void OverTheSpaceCenter_ItGoesOnFromItsLastSample(double after)
        {
            Recording rec = Stage(false, LastUT);
            double ut = LastUT + after;
            world.StandAt(ut, "Kerbin");
            CelestialBody kerbin = world["Kerbin"];
            Assert.True(ParsekKSC.TryResolveKscTailPose(rec, rec.OrbitSegments[0], ut, Ground, Body, out ParsekKSC.KscPoseResolution pose, Turn));
            Assert.InRange((pose.WorldPos - kerbin.position - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude, 0.0, Fading(ut) + 0.05);
        }

        private const double Hole = 0.18, CoastEndUT = LastUT + 60.0;

        private static TrackSection Section(bool besideItsParent, List<TrajectoryPoint> own, SegmentEnvironment environment = SegmentEnvironment.ExoBallistic)
            => new TrackSection
            {
                referenceFrame = besideItsParent ? ReferenceFrame.Relative : ReferenceFrame.Absolute, environment = environment,
                startUT = own[0].ut, endUT = own[own.Count - 1].ut, checkpoints = new List<OrbitSegment>(),
                anchorRecordingId = besideItsParent ? "ship" : null, bodyFixedFrames = besideItsParent ? own : null,
                frames = besideItsParent ? own.Select(p => new TrajectoryPoint { ut = p.ut, bodyName = p.bodyName, rotation = p.rotation, latitude = 40.0 }).ToList() : own,
            };

        // Samples up to LastUT, a recorded coast that begins a moment later, and samples again a moment after its end.
        private Recording Coast(bool besideItsParent, double hole, bool samplesAgain, SegmentEnvironment before = SegmentEnvironment.ExoBallistic)
        {
            OrbitSegment coast = Fall(LastUT + hole, predicted: false);
            coast.endUT = CoastEndUT;
            List<TrajectoryPoint> first = Enumerable.Range(0, 5).Select(k => Sample(coast, LastUT - 2.0 + 0.5 * k)).ToList();
            List<TrajectoryPoint> second = Enumerable.Range(0, 5).Select(k => Sample(coast, CoastEndUT + hole + 0.5 * k)).ToList();
            var rec = new Recording
            {
                RecordingId = "stage", VesselName = "Stage", IsDebris = true, TreeId = "t", ParentAnchorRecordingId = besideItsParent ? "ship" : null,
                Points = samplesAgain ? first.Concat(second).ToList() : first.ToList(), OrbitSegments = new List<OrbitSegment> { coast },
                TrackSections = new List<TrackSection>
                {
                    Section(besideItsParent, first, before),
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic, source = TrackSectionSource.Checkpoint,
                        startUT = coast.startUT, endUT = coast.endUT, checkpoints = new List<OrbitSegment> { coast }, frames = new List<TrajectoryPoint>(),
                    },
                },
            };
            if (samplesAgain)
                rec.TrackSections.Add(Section(besideItsParent, second));
            return rec;
        }

        // catches: GHOST-STOPS-IN-A-SHORT-HOLE-BESIDE-AN-ORBIT, a stage held on its last sample for 0.18 s and then 307 m on.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void OverAShortHoleBesideARecordedOrbit_TheGhostFliesOn(bool besideItsParent, bool samplesAgain)
        {
            Recording rec = Coast(besideItsParent, Hole, samplesAgain);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double ut in samplesAgain
                ? new[] { LastUT + 0.01, LastUT + 0.1, LastUT + 0.179, CoastEndUT, CoastEndUT + 0.1, CoastEndUT + 0.179 }
                : new[] { LastUT + 0.01, LastUT + 0.1, LastUT + 0.179 })
            {
                Assert.InRange(OffItsOrbit(positioner, rec, ut), 0.0, 0.5);
                Assert.InRange(OffItsOrbit(positioner, rec, ut, 11234.5), 0.0, 0.5);
                int cached = 0;
                GhostMapPlacementResolver.PlacementPlan icon = GhostMapPlacementResolver.Plan(rec, ut, ref cached);
                Assert.Equal(GhostMapPlacementResolver.PlacementSource.OrbitTail, icon.Source);
                Assert.InRange(ut, icon.Segment.startUT, icon.Segment.endUT);
            }
        }

        [Fact]
        public void ALongerHole_AndAShipOnTheGround_AreNotFlownOver()
        {
            Assert.True(OrbitAcrossShortHole.TryFind(Coast(false, 0.5, true), LastUT + 0.3, out _, out _, out _));
            Recording gone = Coast(true, 0.6, true);
            Assert.False(OrbitAcrossShortHole.TryFind(gone, LastUT + 0.3, out _, out _, out _));
            Assert.False(OrbitAcrossShortHole.TryFind(gone, CoastEndUT + 0.3, out _, out _, out _));
            world.StandAt(LastUT + 0.3, "Kerbin");
            Assert.False(ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _)
                .TryResolvePlaybackWorldPosition(0, gone, new GhostPlaybackState(), LastUT + 0.3, out _));
            Assert.False(OrbitAcrossShortHole.TryFind(Coast(false, Hole, true, SegmentEnvironment.SurfaceStationary), LastUT + 0.1, out _, out _, out _));
            Recording rec = Coast(false, Hole, true);
            foreach (double ut in new[] { LastUT - 0.1, LastUT + Hole, LastUT + 30.0, CoastEndUT + Hole, double.NaN })
                Assert.False(OrbitAcrossShortHole.TryFind(rec, ut, out _, out _, out _));
        }

        [Fact]
        public void OverTheSpaceCenter_ItFliesOnOverAShortHole()
        {
            Recording rec = Coast(false, Hole, false);
            double ut = LastUT + 0.1;
            world.StandAt(ut, "Kerbin");
            int cached = 0, source = -1;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(rec, ref cached, ref source, ut, Ground, NoAnchor, out ParsekKSC.KscPoseResolution pose, Body, Turn));
            Assert.InRange((pose.WorldPos - world["Kerbin"].position - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude, 0.0, 0.5);
        }

        // catches: the draw left on the flat points where the read behind it (tested above) is on the orbit.
        [Fact]
        public void TheDrawAsksForTheOrbitOverAShortHole_BeforeItsFlatPoints()
        {
            string draw = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                SyntheticRecordingTests.ResolveProjectRoot(), "Source", "Parsek", "Controllers", "ParsekFlightGhostPositioner.cs")));
            int entry = draw.IndexOf("void InterpolateAndPositionEntryCore(", StringComparison.Ordinal);
            int hole = draw.IndexOf("OrbitAcrossShortHole.TryFind(traj, ut,", entry, StringComparison.Ordinal);
            Assert.InRange(hole, entry, draw.IndexOf("pointFrameSource: \"flat-points\"", entry, StringComparison.Ordinal));
        }

        private bool Ground(string body, double lat, double lon, double alt, out Vector3d at, out Quaternion attitude)
        {
            (at, attitude) = (world[body].GetWorldSurfacePosition(lat, lon, alt), ParsekFlight.PlaybackBodyRotationForTesting(world[body]));
            return true;
        }

        private bool Body(string body, out Vector3d at, out double mu)
        {
            (at, mu) = (world[body].position, world[body].gravParameter);
            return true;
        }

        private bool Turn(string body, BodyFixedTurn shift, out GhostPlaybackLogic.TailPlanetTurn turn)
            => GhostPlaybackLogic.TryResolveTailPlanetTurn(world[body], shift, out turn);

        private static bool NoAnchor(Recording rec, TrackSection section, int index, double ut, out ParsekKSC.KscAnchorFrame anchor)
        {
            anchor = default(ParsekKSC.KscAnchorFrame);
            return false;
        }
    }
}
