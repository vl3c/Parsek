using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Where a recording goes over from its samples to an orbit, the ghost goes on where it was: no step aside, and no
    /// stop. A stage dropped over Kerbin, its samples 3 m off the orbit that was predicted for it.
    /// And a lander recorded beside a mother ship on an orbit is where its own samples say.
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
            RecordingStore.ResetForTesting();
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            ParsekFlight.AngleAxisOverrideForTesting = TrajectoryMath.PureAngleAxis;
        }

        public void Dispose()
        {
            ParsekFlight.LookRotationOverrideForTesting = null;
            ParsekFlight.AngleAxisOverrideForTesting = null;
            RecordedRelativeAnchorPoseResolver.ResetForTesting();
            RecordingStore.ResetForTesting();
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
        [InlineData(false, 0.111)]
        [InlineData(false, 0.256)]
        [InlineData(true, 0.256)]
        public void OverTheSpaceCenter_ItGoesOnFromItsLastSample(bool besideItsParent, double after)
        {
            Recording rec = Stage(besideItsParent, LastUT);
            double ut = LastUT + after;
            world.StandAt(ut, "Kerbin");
            CelestialBody kerbin = world["Kerbin"];
            Assert.True(ParsekKSC.TryResolveKscTailPose(rec, rec.OrbitSegments[0], ut, Ground, Body, out ParsekKSC.KscPoseResolution pose, Turn));
            Assert.InRange((pose.WorldPos - kerbin.position - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude, Fading(ut) - 0.05, Fading(ut) + 0.05);
        }

        public enum Launch { InSpace, Tilted, ToTheGround, TurnedWithoutItsParent }

        // What fades is what was recorded, 3 m, whatever turn a launch draws the path with: none, one about an axis that is not
        // the pole (from Minmus, or a tour), the planet's own for a fall that ends on the ground, or a part of it to meet a moon.
        // catches: the tilt read with the ground of the drawn moment instead of the sample's (up to 55 m aside, 700 km out), and over
        // the Space Center no fade at all for a stage recorded beside its parent.
        [Theory]
        [InlineData(Launch.InSpace, false)]
        [InlineData(Launch.InSpace, true)]
        [InlineData(Launch.Tilted, false)]
        [InlineData(Launch.Tilted, true)]
        [InlineData(Launch.ToTheGround, false)]
        [InlineData(Launch.ToTheGround, true)]
        [InlineData(Launch.TurnedWithoutItsParent, true)]
        public void HoweverALaunchIsTurned_OnlyTheRecordedStepFades(Launch how, bool besideItsParent)
        {
            const double Later = 11234.5;
            Recording rec = Stage(besideItsParent, LastUT);
            OrbitSegment tail = rec.OrbitSegments[0], drawn = tail;
            var bodies = new LoopTurnBackBodies(how == Launch.ToTheGround ? new HashSet<string> { "Kerbin" } : new HashSet<string>(), new[] { "stage", "ship" }, null)
                { DrawnInSpace = how == Launch.Tilted };
            // A parent unticked in the mission is not drawn, and the stage goes by its own samples (DrawsFromOwnSamples).
            bool alone = how == Launch.TurnedWithoutItsParent;
            if (alone)
                bodies.PathTurn = new LoopPathTurn(new Dictionary<string, double> { ["Kerbin"] = 0.4 });
            bodies.SetDrawnWith(new Dictionary<string, LoopTurnBackBodies> { ["stage"] = bodies, ["ship"] = alone ? null : bodies });
            LaunchCutClock clock = null;
            CelestialBody kerbin = world["Kerbin"];
            if (how == Launch.ToTheGround)
                rec.TerminalStateValue = TerminalState.Destroyed;
            if (how == Launch.Tilted)
            {
                TrajectoryMath.AxisTurn tilt = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.6, 0.8), 75.0);
                clock = LaunchCutClock.OfTour(new[]
                {
                    LaunchSideTurn.OfPiece(tilt, double.NegativeInfinity, double.PositiveInfinity, "Kerbin",
                        (body, ut) => world[body].initialRotation + 360.0 * (ut / world[body].rotationPeriod % 1.0)),
                }, body => body);
                // The flight view is handed a tour's orbits turned; the Space Center turns them itself.
                rec.OrbitSegments[0] = drawn = tilt.Turn(tail);
            }
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double after in new[] { 0.256, 2.5 })
            {
                double ut = LastUT + after;
                TrajectoryPoint fall = Sample(tail, ut);
                world.StandAt(ut + Later, "Kerbin");
                double behindTheGround = alone ? 360.0 * (0.6 * Later) / kerbin.rotationPeriod : 0.0;
                Vector3d on = how == Launch.ToTheGround || alone
                    ? kerbin.GetWorldSurfacePosition(fall.latitude, fall.longitude - behindTheGround, fall.altitude)
                    : kerbin.position + world.OrbitPos(drawn, ut).xzy;
                var state = new GhostPlaybackState { loopCycleIndex = 1 };
                GhostPlaybackLogic.StampLoopTurnBack(state, bodies, ut + Later);
                state.launchCut = clock;
                state.shadowSections = alone;
                Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, state, ut, out Vector3d at));
                Assert.InRange((at - on).magnitude, Fading(ut) - 0.05, Fading(ut) + 0.05);
                Assert.True(ParsekKSC.TryResolveKscTailPose(rec, tail, ut, Ground, Body, out ParsekKSC.KscPoseResolution pose, Turn, -Later,
                    new LoopTurnBack(Later, bodies, ut) { ShadowSections = alone }.WithLaunchTurn(clock, ut)));
                Assert.InRange((pose.WorldPos - on).magnitude, Fading(ut) - 0.05, Fading(ut) + 0.05);
            }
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

        // catches: a launch turned from the recorded one that takes the recorded orbit over the hole, 1000 km from its own.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OverAShortHole_ATurnedLaunchFliesOnAlongItsOwnOrbit(bool samplesAgain)
        {
            Recording rec = Coast(false, Hole, samplesAgain);
            OrbitSegment own = rec.OrbitSegments[0];
            own.longitudeOfAscendingNode += 30.0;
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double ut in samplesAgain ? new[] { LastUT + 0.1, CoastEndUT + 0.1 } : new[] { LastUT + 0.1 })
            {
                Assert.InRange((At(own) - world.OrbitPos(own, ut).xzy).magnitude, 0.0, 0.5);
                // With no orbit of its own beside the hole it stays with its samples.
                OrbitSegment elsewhere = own;
                elsewhere.startUT = CoastEndUT + 500.0;
                elsewhere.endUT = CoastEndUT + 600.0;
                Assert.True((At(elsewhere) - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude > 1.0);

                Vector3d At(OrbitSegment orbit)
                {
                    var window = new Parsek.Reaim.ReaimedTrajectory(rec, new List<OrbitSegment> { orbit }, null, 0.0, null, null,
                        double.NaN, CoastEndUT + 400.0, 30.0);
                    world.StandAt(ut, "Kerbin");
                    Assert.True(positioner.TryResolvePlaybackWorldPosition(0, window, new GhostPlaybackState(), ut, out Vector3d at));
                    return at - world["Kerbin"].position;
                }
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

        // catches: a hole flown over that the log does not name, so that a flight of the game cannot show the rule at work.
        [Fact]
        public void OverAShortHole_TheLogNamesTheHoleAndItsOrbit()
        {
            var log = new List<string>();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            Recording rec = Coast(false, Hole, samplesAgain: true);
            string Line(string tag, double from, double to, string orbit) => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[{0}] Short hole flown along the orbit beside it: rec={1} hole={2:F2}..{3:F2} orbit={4} body=Kerbin", tag, rec.RecordingId, from, to, orbit);
            foreach (double ut in new[] { LastUT - 0.1, LastUT + 0.1, CoastEndUT - 0.1, CoastEndUT + 0.1 })
                AskedBy(DrawnBy.InRange, rec, ut);
            Assert.Equal(2, log.Count(l => l.Contains("Short hole flown")));
            Assert.Contains(log, l => l.Contains(Line("Engine", LastUT, LastUT + Hole, "after")));
            Assert.Contains(log, l => l.Contains(Line("Engine", CoastEndUT, CoastEndUT + Hole, "before")));

            rec = Coast(false, Hole, false);
            world.StandAt(LastUT + 0.1, "Kerbin");
            int cached = 0, source = -1;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(rec, ref cached, ref source, LastUT + 0.1, Ground, NoAnchor, out _, Body, Turn));
            Assert.Contains(log, l => l.Contains(Line("KSCGhost", LastUT, LastUT + Hole, "after")));
        }

        public enum Drawn { AsRecorded, BesideItsParent, OnItsOwnOrbit, WithNoneOfItsOwn }

        public enum DrawnBy { InRange, Loop, LoadedModel }

        // What a draw path of the engine asks the positioner for, and what it hands over.
        private sealed class Asked : IGhostPositioner
        {
            public readonly List<(string Call, IPlaybackTrajectory Of)> Calls = new List<(string, IPlaybackTrajectory)>();
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add(("samples", traj));
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) => Calls.Add(("beside", traj));
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double before, out double after)
            {
                before = after = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) => Calls.Add(("samples", traj));
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) => Calls.Add(("surface", traj));
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) => Calls.Add(("orbit", traj));
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add(("samples", traj));
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 at)
            {
                at = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        private static List<(string Call, IPlaybackTrajectory Of)> AskedBy(DrawnBy path, IPlaybackTrajectory slot, double ut)
        {
            var asked = new Asked();
            var engine = new GhostPlaybackEngine(asked);
            var state = new GhostPlaybackState();
            if (path == DrawnBy.InRange)
                engine.PositionInRangeGhost(0, slot, state, ut, true, out bool _);
            else
                typeof(GhostPlaybackEngine).GetMethod(path == DrawnBy.Loop ? "PositionLoopAtPlaybackUT" : "PositionLoadedGhostAsRecorded",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(engine, path == DrawnBy.Loop
                        ? new object[] { 0, slot, state, ut, true, "test" } : new object[] { 0, slot, state, ut });
            return asked.Calls;
        }

        private static Parsek.Reaim.ReaimedTrajectory TurnedLaunchOf(Recording rec, bool orbitBesideTheHole)
        {
            OrbitSegment own = rec.OrbitSegments[0];
            own.longitudeOfAscendingNode += 30.0;
            if (!orbitBesideTheHole)
                (own.startUT, own.endUT) = (CoastEndUT + 500.0, CoastEndUT + 600.0);
            return new Parsek.Reaim.ReaimedTrajectory(rec, new List<OrbitSegment> { own }, null, 0.0, null, null, double.NaN, CoastEndUT + 400.0, 30.0);
        }

        // catches: a model left on its last sample where every distance and the icon fly on (24 to 307 m, a loop's second ghost), and a
        // turned launch drawn along the orbit of the recorded flight, 1000 km from its own: the engine swaps it for its recording first.
        [Theory]
        [InlineData(DrawnBy.InRange, Drawn.AsRecorded)]
        [InlineData(DrawnBy.InRange, Drawn.BesideItsParent)]
        [InlineData(DrawnBy.InRange, Drawn.OnItsOwnOrbit)]
        [InlineData(DrawnBy.InRange, Drawn.WithNoneOfItsOwn)]
        [InlineData(DrawnBy.Loop, Drawn.AsRecorded)]
        [InlineData(DrawnBy.Loop, Drawn.BesideItsParent)]
        [InlineData(DrawnBy.Loop, Drawn.OnItsOwnOrbit)]
        [InlineData(DrawnBy.Loop, Drawn.WithNoneOfItsOwn)]
        [InlineData(DrawnBy.LoadedModel, Drawn.AsRecorded)]
        [InlineData(DrawnBy.LoadedModel, Drawn.BesideItsParent)]
        [InlineData(DrawnBy.LoadedModel, Drawn.OnItsOwnOrbit)]
        [InlineData(DrawnBy.LoadedModel, Drawn.WithNoneOfItsOwn)]
        public void OverAShortHole_EveryDrawPlacesTheModelWhereTheDistancesReadIt(DrawnBy path, Drawn how)
        {
            Recording rec = Coast(how == Drawn.BesideItsParent, Hole, samplesAgain: true);
            IPlaybackTrajectory slot = how == Drawn.AsRecorded || how == Drawn.BesideItsParent
                ? rec : (IPlaybackTrajectory)TurnedLaunchOf(rec, how == Drawn.OnItsOwnOrbit);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double ut in new[] { LastUT + 0.1, CoastEndUT + 0.1 })
            {
                (string call, IPlaybackTrajectory of) = Assert.Single(AskedBy(path, slot, ut));
                world.StandAt(ut, "Kerbin");
                Assert.True(positioner.TryResolvePlaybackWorldPosition(0, slot, new GhostPlaybackState(), ut, out Vector3d read));
                read -= world["Kerbin"].position;
                if (how == Drawn.WithNoneOfItsOwn)
                {
                    Assert.Equal("samples", call);
                    Assert.Same(rec, of);
                    Assert.True((read - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude > 1.0);
                    continue;
                }
                Assert.Equal("orbit", call);
                Assert.Same(slot, of);
                // What PositionFromOrbit reads for the trajectory it is handed.
                Assert.True(GhostPlaybackEngine.TryFindOrbitAcrossShortHole(of, ut, out OrbitSegment on, out int _));
                Assert.InRange((read - world.OrbitPos(on, ut).xzy).magnitude, 0.0, 0.5);
            }
        }

        // A row with one point or none is placed by other branches of the same draws.
        [Theory]
        [InlineData(DrawnBy.InRange, 0)]
        [InlineData(DrawnBy.InRange, 1)]
        [InlineData(DrawnBy.LoadedModel, 0)]
        [InlineData(DrawnBy.LoadedModel, 1)]
        public void ARowOfOrbits_FliesOnOverAShortHoleToo(DrawnBy path, int points)
        {
            Recording rec = Coast(false, Hole, samplesAgain: true);
            rec.Points = rec.Points.Take(points).ToList();
            const double At = LastUT + 0.1;
            Assert.Equal(("orbit", (IPlaybackTrajectory)rec), Assert.Single(AskedBy(path, rec, At)));
            Parsek.Reaim.ReaimedTrajectory turned = TurnedLaunchOf(rec, orbitBesideTheHole: true);
            Assert.Equal(("orbit", (IPlaybackTrajectory)turned), Assert.Single(AskedBy(path, turned, At)));
            // Never along the orbit of the recorded flight: on its point, or left where it is.
            Assert.DoesNotContain(AskedBy(path, TurnedLaunchOf(rec, orbitBesideTheHole: false), At), c => c.Call == "orbit");
        }

        // catches: a new draw path that puts a ghost on its flat points without asking for the orbit over a hole, as the loops did.
        [Fact]
        public void EveryDrawPathAsksForTheOrbitOverAShortHole_BeforeItsFlatPoints()
        {
            var paths = new List<string>();
            string root = System.IO.Path.Combine(SyntheticRecordingTests.ResolveProjectRoot(), "Source", "Parsek");
            foreach (string file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                string raw = SourceTextCache.ReadAllText(file);
                if (raw.IndexOf("positioner.", StringComparison.Ordinal) < 0)
                    continue;
                string code = SourceScanText.StripCSharpComments(raw).Replace("\r", "");
                foreach (Match call in Regex.Matches(code, @"\bpositioner\s*\??\.\s*(InterpolateAndPosition|PositionLoop|PositionAtPoint)\("))
                {
                    Match method = Regex.Matches(code.Substring(0, call.Index), @"\n        (?:private|internal|public)[^\n;=]*?\b(\w+)\(").Cast<Match>().Last();
                    bool asks = code.IndexOf("TryPositionAcrossShortHole(", method.Index, call.Index - method.Index, StringComparison.Ordinal) >= 0;
                    paths.Add(method.Groups[1].Value + " " + call.Groups[1].Value + (asks ? "" : " without asking"));
                }
            }
            paths.Sort(StringComparer.Ordinal);
            Assert.Equal(new[]
            {
                // Held at the end of a recording that ends with its last sample.
                "PositionGhostAtRecordingEndpoint PositionAtPoint without asking",
                "PositionInRangeGhost InterpolateAndPosition",
                "PositionInRangeGhost PositionAtPoint",
                "PositionLoadedGhostAsRecorded InterpolateAndPosition",
                "PositionLoadedGhostAsRecorded PositionAtPoint",
                "PositionLoopFrom PositionLoop",
                "TryPositionReanchoredStationApproach InterpolateAndPosition",
            }, paths);
            // And what they ask is what places the ghost on an orbit.
            string orbits = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                root, "Controllers", "ParsekFlightGhostPositioner.Orbit.cs")));
            int own = orbits.IndexOf("GhostPlaybackEngine.TryFindOrbitAcrossShortHole(traj, ut,", StringComparison.Ordinal);
            Assert.InRange(own, 0, orbits.IndexOf("if (!TryPositionRecordedLaunch(", StringComparison.Ordinal));

            // The preview of a recording in flight and the ships of a chain do not go through the engine: they ask the positioner.
            string host = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                root, "Controllers", "ParsekFlightPlaybackHost.cs")));
            MatchCollection flat = Regex.Matches(host, @"Positioner\.InterpolateAndPosition\([^;]*;");
            Assert.Equal(2, flat.Count);
            Assert.All(flat.Cast<Match>(), call => Assert.Contains("overShortHoles: true", call.Value));
            Assert.InRange(orbits.IndexOf("overShortHoles && OrbitAcrossShortHole.TryFind(", StringComparison.Ordinal), 0,
                orbits.IndexOf("InterpolateAndPosition(ghost, points, ref cachedIndex", StringComparison.Ordinal));
        }

        // catches: the icon of a turned launch on the orbit of the recorded flight over the hole.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OverAShortHole_TheIconOfATurnedLaunchIsOnItsOwnOrbitOrOnItsSamples(bool orbitBesideTheHole)
        {
            Recording rec = Coast(false, Hole, samplesAgain: true);
            List<OrbitSegment> drawn = TurnedLaunchOf(rec, orbitBesideTheHole).OrbitSegments;
            var resolver = new GhostMapPlacementResolver("t", "t", "t-", null, name => world[name]);
            foreach (double ut in new[] { LastUT + 0.1, CoastEndUT + 0.1 })
            {
                world.StandAt(ut, "Kerbin");
                int cached = 0;
                OrbitSegment? aimed = GhostMapPresence.AimedOrbitAmong(rec, drawn, ut);
                Assert.True(resolver.TryResolve(rec, 0, ut, 0.0, ref cached, out GhostMapPlacementResolver.GhostMapPlacement icon, aimedOrbit: aimed));
                Vector3d at = icon.WorldPos - world["Kerbin"].position;
                if (orbitBesideTheHole)
                {
                    Assert.InRange((at - world.OrbitPos(drawn[0], ut).xzy).magnitude, 0.0, 0.5);
                    continue;
                }
                Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, icon.Source);
                Assert.InRange((at - world.OrbitPos(rec.OrbitSegments[0], ut).xzy).magnitude, 1.0, 1000.0);
            }
            // Where the recorded orbit would not answer either, nothing is said about it.
            Assert.Null(GhostMapPresence.AimedOrbitAmong(rec, drawn, LastUT - 0.3));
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

        private static readonly Vector3d FromTheMotherShip = new Vector3d(1200.0, -700.0, 1500.0);

        // A mother ship on a stored orbit, a lander 2 km from it that was recorded beside it and over the ground, and a kerbal
        // 5 m from the lander. stored: her orbit kept how she stood. withPoints: her section holds points beside the orbit.
        private RecordingTree LanderBesideItsMotherShip(bool stored, bool withPoints = false)
        {
            OrbitSegment orbit = Fall(LastUT - 100.0, predicted: false);
            orbit.eccentricity = 0.01;
            orbit.semiMajorAxis = 700000.0;
            if (stored)
                orbit.orbitalFrameRotation = new Quaternion(0f, 0.6f, 0f, 0.8f);
            var tree = new RecordingTree { Id = "t", TreeName = "Lander", RootRecordingId = "ship" };
            tree.Recordings["ship"] = new Recording
            {
                RecordingId = "ship", VesselName = "Ship", TreeId = "t", OrbitSegments = new List<OrbitSegment> { orbit },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic, source = TrackSectionSource.Checkpoint,
                        startUT = orbit.startUT, endUT = orbit.endUT, checkpoints = new List<OrbitSegment> { orbit },
                        frames = withPoints ? new List<TrajectoryPoint> { Sample(orbit, orbit.startUT), Sample(orbit, orbit.endUT) } : new List<TrajectoryPoint>(),
                    },
                },
            };
            tree.Recordings["lander"] = Beside("lander", "ship", orbit, Vector3d.zero, FromTheMotherShip);
            tree.Recordings["kerbal"] = Beside("kerbal", "lander", orbit, FromTheMotherShip, new Vector3d(3.0, 4.0, 0.0));
            tree.Recordings["kerbal"].TrackSections[0] = NoOwnSamples(tree.Recordings["kerbal"].TrackSections[0]);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        private static TrackSection NoOwnSamples(TrackSection section)
        {
            section.bodyFixedFrames = null;
            return section;
        }

        private static readonly Quaternion Stood = TrajectoryMath.PureAngleAxis(70f, new Vector3(1f, 2f, 3f).normalized);

        private Recording Beside(string id, string anchor, OrbitSegment orbit, Vector3d anchorFromOrbit, Vector3d fromAnchor)
        {
            var own = new List<TrajectoryPoint>();
            var offsets = new List<TrajectoryPoint>();
            for (double ut = LastUT - 20.0; ut <= LastUT; ut += 0.5)
            {
                world.StandAt(ut, "Kerbin");
                CelestialBody body = world["Kerbin"];
                Vector3d at = world.OrbitPos(orbit, ut).xzy + body.position + anchorFromOrbit + fromAnchor;
                own.Add(new TrajectoryPoint
                {
                    ut = ut, bodyName = "Kerbin", latitude = body.GetLatitude(at), longitude = body.GetLongitude(at),
                    altitude = (at - body.position).magnitude - body.Radius,
                    rotation = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(ParsekFlight.PlaybackBodyRotationForTesting(body)), Stood),
                });
                Vector3 local = TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(Stood), (Vector3)fromAnchor);
                offsets.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = local.x, longitude = local.y, altitude = local.z, rotation = Quaternion.identity });
            }
            return new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "t", Points = offsets.ToList(), OrbitSegments = new List<OrbitSegment>(),
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        // The recorder closes a section up to a sample interval after its last sample.
                        referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.ExoBallistic, startUT = own[0].ut, endUT = LastUT + 1.0,
                        anchorRecordingId = anchor, frames = offsets, bodyFixedFrames = own, checkpoints = new List<OrbitSegment>(),
                    },
                },
            };
        }

        public enum Loop { None, InSpace, OverItsGround, OverItsGroundWithPoints, TurnedWhole }

        private static LoopTurnBackBodies DrawnAs(Loop loop, RecordingTree tree)
        {
            string[] ids = tree.Recordings.Keys.ToArray();
            var bodies = new LoopTurnBackBodies(loop == Loop.InSpace ? new HashSet<string>() : new HashSet<string> { "Kerbin" }, ids,
                tree.Recordings.Values.Select(r => (object)r.TrackSections).ToArray())
            {
                PathTurn = loop == Loop.TurnedWhole ? LoopPathTurn.WithGround : null,
            };
            bodies.SetDrawnWith(ids.ToDictionary(k => k, k => bodies));
            return bodies;
        }

        // The lander stands from its mother ship as it did: as far, as far up, and as far north.
        private void AsRecordedFrom(Vector3d ship, Vector3d lander, double ut, OrbitSegment orbit, double within = 1.0)
        {
            Vector3d centre = world["Kerbin"].position, up = world.OrbitPos(orbit, ut).xzy.normalized, off = lander - ship;
            Assert.InRange(off.magnitude - FromTheMotherShip.magnitude, -within, within);
            Assert.InRange(Vector3d.Dot(off, (ship - centre).normalized) - Vector3d.Dot(FromTheMotherShip, up), -within, within);
            Assert.InRange(off.y - FromTheMotherShip.y, -within, within);
        }

        // catches: GHOST-LANDER-OFF-ITS-PLACE-BESIDE-A-COASTING-MOTHERSHIP: 2 km of offset laid along the mother ship's orbit, which is
        // how a ship is drawn whose attitude nobody recorded, up to 3.4 km from where the lander was. And the lander left over its ground,
        // half a planet from her, in a loop that starts part of a day later: such a loop leaves an orbit in space where the ground turns on.
        [Theory]
        [InlineData(Loop.None)]
        [InlineData(Loop.InSpace)]
        [InlineData(Loop.OverItsGround)]
        [InlineData(Loop.OverItsGroundWithPoints)]
        [InlineData(Loop.TurnedWhole)]
        public void BesideAMotherShipOfUnknownAttitude_ALanderIsWhereItWasFromHer(Loop loop)
        {
            RecordingTree tree = LanderBesideItsMotherShip(stored: false, withPoints: loop == Loop.OverItsGroundWithPoints);
            OrbitSegment orbit = tree.Recordings["ship"].OrbitSegments[0];
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            foreach (double ut in new[] { LastUT - 20.0, LastUT - 10.3, LastUT, LastUT + 0.8 })
            {
                double live = ut + (loop == Loop.None ? 0.0 : 11234.5);
                world.StandAt(live, "Kerbin");
                Vector3d At(string id)
                {
                    var state = new GhostPlaybackState { loopCycleIndex = loop == Loop.None ? -1 : 1 };
                    if (loop != Loop.None)
                        GhostPlaybackLogic.StampLoopTurnBack(state, DrawnAs(loop, tree), live);
                    Assert.True(positioner.TryResolvePlaybackWorldPosition(0, tree.Recordings[id], state, ut, out Vector3d at), id + " " + (ut - LastUT));
                    return at;
                }
                Vector3d ship = At("ship"), lander = At("lander");
                // Past its last sample it goes on straight, 3 m off her curve after 0.8 s.
                AsRecordedFrom(ship, lander, ut, orbit, ut > LastUT ? 4.0 : 1.0);
                if (ut < LastUT)
                    Assert.InRange((At("kerbal") - lander).magnitude, 4.9, 5.1);
            }
        }

        // The map draws the same lander from its own samples: its icon, and its line whatever moment the launch is at.
        [Theory]
        [InlineData(Loop.InSpace, false)]
        [InlineData(Loop.OverItsGround, false)]
        [InlineData(Loop.OverItsGround, true)]
        public void OnTheMap_ItsIconAndItsLineAreBesideHerToo(Loop loop, bool stored)
        {
            RecordingTree tree = LanderBesideItsMotherShip(stored);
            OrbitSegment orbit = tree.Recordings["ship"].OrbitSegments[0];
            Recording lander = tree.Recordings["lander"];
            TrajectoryPoint sample = lander.TrackSections[0].bodyFixedFrames[10];
            const double Later = 11234.5;
            world.StandAt(sample.ut + Later, "Kerbin");
            LoopTurnBackBodies bodies = DrawnAs(loop, tree);
            CelestialBody kerbin = world["Kerbin"];
            Vector3d ship = world.OrbitPos(orbit, sample.ut).xzy + kerbin.position;

            int cached = 0;
            var turnBack = new LoopTurnBack(Later, bodies, sample.ut);
            GhostMapPlacementResolver.PlacementPlan icon = GhostMapPlacementResolver.Plan(lander, sample.ut, ref cached);
            AsRecordedFrom(ship, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(icon, 0.0, turnBack).WorldPosition(
                kerbin, icon.Sampled.latitude, icon.Sampled.longitude, icon.Sampled.altitude), sample.ut, orbit);

            // The launch is over the ground again, and its line still shows this stretch where it was flown.
            foreach (double drawnUT in new[] { sample.ut, LastUT + 5000.0 })
            {
                var late = new LoopTurnBack(Later, bodies, drawnUT);
                Assert.Equal(Later, late.AnchoredBodyFixedShiftFor("ship", "Kerbin", sample.ut).Seconds);
                GhostTrajectoryPolylineRenderer.LegDrawPlace(sample.latitude, sample.longitude, new[] { "ship" }, 0,
                    late.BodyFixedShiftFor("Kerbin"), late, "Kerbin", 0.0, kerbin, out double lat, out double lon, sample.ut);
                AsRecordedFrom(ship, kerbin.GetWorldSurfacePosition(lat, lon, sample.altitude), sample.ut, orbit);
            }
            // A kerbal beside the lander goes with it, and past the orbit's end the ground is back.
            Assert.Equal(Later, turnBack.AnchoredBodyFixedShiftFor("lander", "Kerbin").Seconds);
            Assert.Equal(loop == Loop.InSpace ? Later : 0.0, turnBack.AnchoredBodyFixedShiftFor("ship", "Kerbin", orbit.endUT + 1.0).Seconds);
        }

        [Fact]
        public void BesideAnAnchorOfKnownAttitude_TheAnchorStaysWhatPlacesTheShip()
        {
            RecordingTree tree = LanderBesideItsMotherShip(stored: true);
            world.StandAt(LastUT - 5.0, "Kerbin");
            TrackSection hers = tree.Recordings["ship"].TrackSections[0], its = tree.Recordings["lander"].TrackSections[0];
            Assert.True(ParsekFlight.TryComputeOrbitalCheckpointAnchorPose(
                tree.Recordings["ship"], hers.checkpoints[0], world["Kerbin"], 0, LastUT - 5.0, out AnchorPose known));
            Assert.False(known.AttitudeIsGuessed);
            RelativeAnchorResolverContext context = ParsekFlight.BuildFlightRelativeAnchorResolverContext(tree, "lander", null, RecordingPlaybackCatalog.Own);
            TrajectoryPoint offset = its.frames[0];
            Vector3d From(AnchorPose anchor) => TrajectoryMath.ResolveRelativePlaybackPosition(
                anchor.WorldPos, anchor.WorldRotation, offset.latitude, offset.longitude, offset.altitude);
            double Moved(TrackSection section, double ut, AnchorPose anchor)
                => (From(RelativeAnchorResolver.SettleOnOwnSamples(context, section, ut, anchor)) - From(anchor)).magnitude;
            Assert.Equal(0.0, Moved(its, LastUT - 5.0, known));

            var guessed = new AnchorPose(known.WorldPos, known.WorldRotation, 0, "ship", attitudeIsGuessed: true);
            Assert.True(Moved(its, LastUT - 5.0, guessed) > 100.0);
            // Farther from its samples than the recorder closes a section after them, or without any.
            Assert.Equal(0.0, Moved(its, LastUT + 3.1, guessed));
            Assert.Equal(0.0, Moved(NoOwnSamples(its), LastUT - 5.0, guessed));
        }

        // The Space Center and the state vectors of the map ask for the anchor there. Over the Space Center an orbit is left in space.
        [Theory]
        [InlineData(Loop.None)]
        [InlineData(Loop.InSpace)]
        [InlineData(Loop.OverItsGround)]
        public void OverTheSpaceCenter_TheLanderIsWhereItWasFromHerToo(Loop loop)
        {
            RecordingTree tree = LanderBesideItsMotherShip(stored: false);
            double ut = LastUT - 10.3, live = ut + (loop == Loop.None ? 0.0 : 11234.5);
            world.StandAt(live, "Kerbin");
            RecordedRelativeAnchorPoseResolver.BodyPoseSourceForTesting = new WorldBodies { Of = this };
            LoopTurnBack turnBack = loop == Loop.None ? default(LoopTurnBack) : new LoopTurnBack(live - ut, DrawnAs(loop, tree), ut);
            Recording lander = tree.Recordings["lander"];
            Assert.True(RecordedRelativeAnchorPoseResolver.TryResolveSectionAnchorPose(lander, lander.TrackSections[0], ut, out AnchorPose anchor));
            bool Anchor(Recording rec, TrackSection section, int index, double at, out ParsekKSC.KscAnchorFrame frame)
            {
                frame = new ParsekKSC.KscAnchorFrame(
                    anchor.WorldPos, anchor.WorldRotation, anchor.BodyFixedRecordingId, anchor.BodyFixedBodyName);
                return true;
            }
            lander.TrackSections[0] = NoOwnSamples(lander.TrackSections[0]);
            int cached = 0, source = -1;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(
                lander, ref cached, ref source, ut, Ground, Anchor, out ParsekKSC.KscPoseResolution pose, Body, Turn, ut - live, turnBack));
            OrbitSegment orbit = tree.Recordings["ship"].OrbitSegments[0];
            AsRecordedFrom(world.OrbitPos(orbit, ut).xzy + world["Kerbin"].position, pose.WorldPos, ut, orbit);
        }

        private sealed class WorldBodies : IAnchorBodyPoseSource
        {
            internal GhostJointStepTests Of;

            public bool TryGetSurfaceWorldPosition(string bodyName, double latitude, double longitude, double altitude, out Vector3d worldPos)
                => Of.Ground(bodyName, latitude, longitude, altitude, out worldPos, out _);

            public bool TryGetBodyWorldRotation(string bodyName, out Quaternion rotation) => Of.Ground(bodyName, 0.0, 0.0, 0.0, out _, out rotation);

            public bool TryGetCoastArcBody(string bodyName, out CoastArcBody body)
            {
                body = default(CoastArcBody);
                return false;
            }
        }
    }
}
