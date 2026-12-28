using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The phasing knob's shift (extra laps, cut laps) on every surface a looped ghost is drawn on:
    /// the map lines, markers and conics, the Space Center ghost, a recorded anchor's pose and the
    /// debris beside a member all read the shift the flight ghost is stamped with, exactly once.
    /// </summary>
    [Collection("Sequential")]
    public class LoopKnobMapShiftTests : IDisposable
    {
        private const double RotationPeriodSeconds = 36000.0; // 1 degree per 100 s
        private const double R = 600000.0;
        private const int Partner = 0, Ship = 1, Tail = 2, Debris = 3;

        private readonly List<string> logLines = new List<string>();

        public LoopKnobMapShiftTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => RotationPeriodSeconds;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            TrajectoryMath.FrameTransform.ResetForTesting();
            MissionPeriodicity.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- fixtures: span [0, 2000]; the launch at 5000 adds 1000 s of laps, the one at 13000 drops 1000 s ----

        private static GhostPlaybackLogic.LoopUnitSet Units(bool withKnob = true)
        {
            var members = new[] { Partner, Ship, Tail };
            var unit = new GhostPlaybackLogic.LoopUnit(
                Partner, members, 0.0, 2000.0, 2000.0, 1000.0, 2000.0, null,
                withKnob ? MissionLoiterKnobTests.MakeClockSchedule() : null, null, null);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [Partner] = unit },
                members.ToDictionary(i => i, i => Partner));
        }

        private static double LoopUTAt(double liveUT, bool withKnob = true)
        {
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                liveUT, 1000.0, 0.0, 2000.0, 2000.0, out double loopUT, out _, out _,
                schedule: withKnob ? MissionLoiterKnobTests.MakeClockSchedule() : null));
            return loopUT;
        }

        private static TrajectoryPoint Point(double ut, double lat, double lon, double alt)
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Kerbin",
                rotation = Quaternion.identity,
            };

        private static Recording Rec(string id) => new Recording
        {
            RecordingId = id, TreeId = "tree", VesselName = id,
            RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
        };

        // The partner is a pad launch, so Kerbin is coupled to the ground for the whole set and the
        // knob is the only shift there.
        private static List<Recording> Recordings()
        {
            var partner = Rec("partner");
            partner.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.Atmospheric,
                startUT = 0, endUT = 2000,
                frames = new List<TrajectoryPoint> { Point(0, 0, 0, 0), Point(2000, 0, 0, 0) },
                checkpoints = new List<OrbitSegment>(),
            });
            var ship = Rec("ship");
            ship.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.ExoBallistic,
                startUT = 0, endUT = 2000, anchorRecordingId = "partner",
                frames = new List<TrajectoryPoint> { Point(0, 5, 0, 0), Point(2000, 5, 0, 0) },
                checkpoints = new List<OrbitSegment>(),
            });
            var tail = Rec("tail");
            tail.TerminalStateValue = TerminalState.Destroyed;
            tail.EndpointBodyName = "Kerbin";
            tail.ExplicitEndUT = 2000;
            tail.OrbitSegments.Add(Fall());
            var debris = Rec("debris");
            debris.LoopSyncParentIdx = Ship;
            return new List<Recording> { partner, ship, tail, debris };
        }

        private static OrbitSegment Fall(bool predicted = true) => new OrbitSegment
        {
            startUT = 0, endUT = 2000, epoch = 0, bodyName = "Kerbin", semiMajorAxis = 640000.0,
            eccentricity = 0.12, inclination = 37.5, longitudeOfAscendingNode = 3.25,
            argumentOfPeriapsis = 71.0, meanAnomalyAtEpoch = 2.6, isPredicted = predicted,
        };

        private static List<IPlaybackTrajectory> AsTrajectories(List<Recording> recs)
            => recs.Cast<IPlaybackTrajectory>().ToList();

        private static CelestialBody FakeBody()
            => (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));

        /// <summary>The flight engine's stamp of member <paramref name="index"/> and the turn-back
        /// the positioner opens for it.</summary>
        private static LoopTurnBack Flight(
            int index, double liveUT, double loopUT, List<IPlaybackTrajectory> trajs,
            GhostPlaybackLogic.LoopUnitSet units, out GhostPlaybackState state)
        {
            state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                new LoopTurnBackBodiesCache(), index, trajs, units), liveUT);
            state.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                index, liveUT, loopUT, units);
            return GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, loopUT);
        }

        private static LoopTurnBack Map(
            int index, double liveUT, double loopUT, List<IPlaybackTrajectory> trajs,
            GhostPlaybackLogic.LoopUnitSet units)
            => GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                index, liveUT, loopUT, trajs, units, new LoopTurnBackBodiesCache());

        // Records the seconds the Space Center asks its planet turn for.
        private static ParsekKSC.KscTailTurnLookup Asked(List<double> into)
            => (string bodyName, BodyFixedTurn seconds, out GhostPlaybackLogic.TailPlanetTurn turn) =>
            {
                into.Add(seconds.Seconds);
                turn = default(GhostPlaybackLogic.TailPlanetTurn);
                return true;
            };

        // ---- map shift == flight shift ----

        [Theory]
        [InlineData(13050.0, 0.0)]     // before the dropped laps
        [InlineData(13150.0, -1000.0)] // past them: earlier than recorded
        [InlineData(5050.0, 0.0)]      // before the added laps
        [InlineData(6450.0, 250.0)]    // inside them, one lap repeated
        [InlineData(7150.0, 1000.0)]   // past them
        public void EveryMapSurface_TakesTheFlightKnobShift_ExactlyOnce(double liveUT, double wantShift)
        {
            GhostPlaybackLogic.LoopUnitSet units = Units();
            List<Recording> recs = Recordings();
            List<IPlaybackTrajectory> trajs = AsTrajectories(recs);
            double loopUT = LoopUTAt(liveUT);

            LoopTurnBack flight = Flight(Partner, liveUT, loopUT, trajs, units, out GhostPlaybackState state);
            Assert.Equal(wantShift, state.bodyFixedShiftSeconds, 6);
            double flightShift = GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, "Kerbin").Seconds;
            Assert.Equal(wantShift, flightShift, 6);

            LoopTurnBack map = Map(Partner, liveUT, loopUT, trajs, units);
            Assert.Equal(flight.KnobShiftSeconds, map.KnobShiftSeconds);
            double legShift = GhostPlaybackLogic.MapBodyFixedShiftSeconds(map, "Kerbin").Seconds;
            Assert.Equal(flightShift, legShift);

            // The drawn longitude of a leg point, and of a Relative leg's shadow point.
            CelestialBody body = FakeBody();
            double wantLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(10.0, flightShift, body);
            Assert.Equal(wantLon, LegLongitude(
                10.0, null, 0, legShift, map, "Kerbin", body), 9);
            Assert.Equal(wantLon, LegLongitude(
                10.0, new[] { "partner" }, 0, legShift, map, "Kerbin", body), 9);

            // The marker takes the knob by parameter and the struct: once, not twice.
            var sample = new GhostMapPlacementResolver.PlacementPlan
                { Source = GhostMapPlacementResolver.PlacementSource.OrbitTail, BodyName = "Kerbin", Segment = Fall() };
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(sample, flightShift, map));
            foreach (bool shadow in new[] { false, true })
            {
                var plan = new GhostMapPlacementResolver.PlacementPlan
                {
                    Source = GhostMapPlacementResolver.PlacementSource.TailSlide, BodyName = "Kerbin",
                    FromRelativeShadow = shadow, ShadowAnchorRecordingId = shadow ? "partner" : null,
                };
                Assert.Equal(flightShift,
                    GhostMapPlacementResolver.ResolvePlacementShiftSeconds(plan, flightShift, map));
            }

            // The Space Center ghost, its own points and a Relative section's.
            var asked = new List<double>();
            ParsekKSC.ResolveKscLoopTurnBack("Kerbin", map, Asked(asked), out BodyFixedTurn own);
            ParsekKSC.ResolveKscAnchoredLoopTurnBack("partner", "Kerbin", map, Asked(asked), out BodyFixedTurn anchored);
            Assert.Equal(flightShift, own.Seconds);
            Assert.Equal(flightShift, anchored.Seconds);
        }

        [Theory]
        [InlineData(13150.0, 13000.0)]
        [InlineData(6450.0, 5000.0)]
        [InlineData(7150.0, 5000.0)]
        public void GroundEndingTail_TurnsByTheFlightTailTurn_OnEverySurface(double liveUT, double launchUT)
        {
            GhostPlaybackLogic.LoopUnitSet units = Units();
            List<Recording> recs = Recordings();
            List<IPlaybackTrajectory> trajs = AsTrajectories(recs);
            double loopUT = LoopUTAt(liveUT);
            Flight(Tail, liveUT, loopUT, trajs, units, out GhostPlaybackState state);
            double want = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                recs[Tail], Fall(), isReplay: true, playbackUT: loopUT, currentUT: liveUT,
                bodyFixedShiftSeconds: state.bodyFixedShiftSeconds);
            Assert.NotEqual(0.0, state.bodyFixedShiftSeconds);
            // The whole launch turns by one value: the launch's own distance from the recording.
            Assert.Equal(-launchUT, want, 6);

            LoopTurnBack map = Map(Tail, liveUT, loopUT, trajs, units);
            Assert.Equal(want, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                recs[Tail], Fall(), liveUT - loopUT, map), 6);
            Assert.Equal(want, GhostMapPlacementResolver.ResolveTailTurnSeconds(recs[Tail],
                new GhostMapPlacementResolver.PlacementPlan
                {
                    Source = GhostMapPlacementResolver.PlacementSource.OrbitTail,
                    BodyName = "Kerbin", Segment = Fall(),
                }, map), 6);
            var asked = new List<double>();
            ParsekKSC.ResolveKscTailTurn(
                recs[Tail], Fall(), loopUT, Asked(asked), loopUT - liveUT, map.KnobShiftSeconds);
            Assert.Equal(want, Assert.Single(asked), 6);

            // The map vessel's own conic seed.
            GhostMapPresence.NoteMapLoopUnits(units);
            GhostMapPresence.CurrentUTNow = () => liveUT;
            LoopTurnBack conic = GhostMapPresence.ResolveMapConicTurnBack(Tail, Fall(), liveUT - loopUT);
            Assert.Equal(want, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                recs[Tail], Fall(), liveUT - loopUT, conic), 6);
        }

        // Where the map line draws the recorded longitude (latitude 0: a pole turn keeps it).
        private static double LegLongitude(double lon, string[] mask, int i, BodyFixedTurn turn, LoopTurnBack turnBack,
            string bodyName, CelestialBody body)
        {
            GhostTrajectoryPolylineRenderer.LegDrawPlace(0.0, lon, mask, i, turn, turnBack, bodyName, 0.0, body,
                out double lat, out double drawn);
            Assert.Equal(0.0, lat);
            return drawn;
        }

        [Fact]
        public void ConicSeed_ReadsNoKnob_OutsideALoopedPredictedTail()
        {
            GhostMapPresence.CurrentUTNow = () => 7150.0;
            GhostMapPresence.NoteMapLoopUnits(Units());
            Assert.Equal(1000.0,
                GhostMapPresence.ResolveMapConicTurnBack(Tail, Fall(), 7150.0 - 1150.0).KnobShiftSeconds, 6);
            Assert.Equal(0.0,
                GhostMapPresence.ResolveMapConicTurnBack(Tail, Fall(predicted: false), 6000.0).KnobShiftSeconds);
            Assert.Equal(0.0, GhostMapPresence.ResolveMapConicTurnBack(Tail, Fall(), 0.0).KnobShiftSeconds);
            Assert.Equal(0.0, GhostMapPresence.ResolveMapConicTurnBack(9, Fall(), 6000.0).KnobShiftSeconds);
            GhostMapPresence.NoteMapLoopUnits(null);
            Assert.Equal(0.0, GhostMapPresence.ResolveMapConicTurnBack(Tail, Fall(), 6000.0).KnobShiftSeconds);
        }

        [Fact]
        public void OrbitOnlyBody_TakesTheWholeReplayOffset_NeverTheKnobOnTop()
        {
            GhostPlaybackLogic.LoopUnitSet units = Units();
            List<IPlaybackTrajectory> trajs = AsTrajectories(Recordings());
            LoopTurnBack map = Map(Partner, 7150.0, 1150.0, trajs, units);
            Assert.Equal(1000.0, map.KnobShiftSeconds, 6);
            Assert.Equal(6000.0, GhostPlaybackLogic.MapBodyFixedShiftSeconds(map, "Mun").Seconds, 6);
            Assert.Equal(6000.0, map.AnchoredBodyFixedShiftFor("partner", "Mun").Seconds, 6);
        }

        [Fact]
        public void Debris_TakesItsParentsKnob_OnTheMap()
        {
            GhostPlaybackLogic.LoopUnitSet units = Units();
            List<IPlaybackTrajectory> trajs = AsTrajectories(Recordings());
            Assert.Equal(1000.0, Map(Debris, 7150.0, 1150.0, trajs, units).KnobShiftSeconds, 6);
        }

        // ---- zero knob: the same bits as before ----

        [Fact]
        public void WithoutARetimedCoast_EveryShiftIsBitIdenticalToTheTurnBackAlone()
        {
            List<IPlaybackTrajectory> trajs = AsTrajectories(Recordings());
            var placements = new List<LoopTurnBack>
            {
                default(LoopTurnBack),
                Map(Partner, 7150.0, 7150.0, trajs, null),                          // no loop
                Map(Partner, 1700.5, LoopUTAt(1700.5, false), trajs, Units(false)), // no schedule
                Map(Partner, 5050.25, LoopUTAt(5050.25), trajs, Units()),           // before the added laps
            };
            for (int k = 0; k < 40; k++)
            {
                double live = 3000.0 + 137.77 * k;
                placements.Add(Map(k % 4, live, LoopUTAt(live, false), trajs, Units(false)));
            }
            foreach (LoopTurnBack tb in placements)
            {
                Assert.Equal(0L, BitConverter.DoubleToInt64Bits(tb.KnobShiftSeconds));
                foreach (string body in new[] { "Kerbin", "Mun", null })
                {
                    SameBits(tb.ShiftFor(body, 0.0).Seconds, tb.BodyFixedShiftFor(body).Seconds);
                    foreach (string anchor in new[] { "partner", "ship", "nobody", null })
                    {
                        double turnBackAlone = LoopTurnBack.ResolveAnchoredShiftSeconds(
                            anchor, body, 0.0, tb.ReplayOffsetSeconds, tb.Bodies);
                        SameBits(turnBackAlone, tb.AnchoredBodyFixedShiftFor(anchor, body).Seconds);
                        SameBits(
                            string.IsNullOrEmpty(anchor) || !tb.IsActive ? 0.0 : turnBackAlone,
                            ParsekFlightGhostPositioner.RecordedAnchorTurnSeconds(tb, new AnchorPose(
                                Vector3d.zero, Quaternion.identity, 0, anchor, anchor, body)).Seconds);
                    }
                }
            }
        }

        private static void SameBits(double want, double got)
            => Assert.Equal(BitConverter.DoubleToInt64Bits(want), BitConverter.DoubleToInt64Bits(got));

        // ---- a dock inside the tree, past the added laps ----

        private static Vector3d Surface(double lon)
        {
            double r = lon * Math.PI / 180.0;
            return new Vector3d(Math.Cos(r), 0.0, Math.Sin(r)) * R;
        }

        private static GhostPlaybackLogic.TailPlanetTurn PlanetTurn(double seconds)
        {
            Assert.True(GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0.0, R, 0.0), Surface(0.0),
                Surface(TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, seconds, FakeBody())),
                out GhostPlaybackLogic.TailPlanetTurn turn));
            return turn;
        }

        [Theory]
        [InlineData(true, 1000.0)]
        [InlineData(false, 0.0)]
        public void DockInsideTheTree_StaysBesideItsPartner_PastTheAddedLaps(bool withKnob, double wantShift)
        {
            GhostPlaybackLogic.LoopUnitSet units = Units(withKnob);
            List<Recording> recs = Recordings();
            List<IPlaybackTrajectory> trajs = AsTrajectories(recs);
            double liveUT = withKnob ? 7150.0 : 6150.0;
            double loopUT = LoopUTAt(liveUT, withKnob);
            Assert.Equal(1150.0, loopUT, 6);

            // The partner's own ghost: its body-fixed sample at the shifted longitude.
            Flight(Partner, liveUT, loopUT, trajs, units, out GhostPlaybackState partnerState);
            double partnerShift = GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(partnerState, "Kerbin").Seconds;
            Assert.Equal(wantShift, partnerShift, 6);
            Vector3d partnerPos = Surface(
                TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, partnerShift, FakeBody()));

            // The ship's: the partner's recorded pose, turned, plus the recorded 5 m offset.
            var tree = new RecordingTree { Id = "tree" };
            tree.AddOrReplaceRecording(recs[Partner]);
            tree.AddOrReplaceRecording(recs[Ship]);
            var context = new RelativeAnchorResolverContext(
                tree, focusRecordingId: "ship", focusTreeId: tree.Id,
                absoluteWorldPositionResolver: p => Surface(p.longitude),
                bodyWorldRotationResolver: p => Quaternion.identity);
            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                context, "partner", loopUT, new HashSet<string>(), out AnchorPose pose, out _));
            LoopTurnBack turnBack = Flight(Ship, liveUT, loopUT, trajs, units, out _);
            double seconds = ParsekFlightGhostPositioner.RecordedAnchorTurnSeconds(turnBack, pose).Seconds;
            Vector3d anchorPos = seconds == 0.0
                ? pose.WorldPos : PlanetTurn(seconds).Apply(Vector3d.zero, pose.WorldPos);
            Vector3d shipPos = anchorPos + new Vector3d(5.0, 0.0, 0.0);

            Assert.Equal(5.0, (shipPos - partnerPos).magnitude, 3);
        }

        [Fact]
        public void LivePose_IsNeverTurnedByTheKnob()
        {
            var turnBack = new LoopTurnBack { KnobShiftSeconds = 1000.0 };
            Assert.Equal(0.0, ParsekFlightGhostPositioner.RecordedAnchorTurnSeconds(
                turnBack, new AnchorPose(Vector3d.zero, Quaternion.identity, -1, "live")));
        }

        // ---- the ambient of the relative and the orbit entries ----

        [Theory]
        [InlineData("RecordedRelative", "InterpolateAndPositionRelative(", "BeginLoopTurnBack(state,")]
        [InlineData("Orbit", "PositionFromOrbit(", "BeginLoopTurnBack(state,")]
        public void PositionerEntry_OpensTheStampedShiftAndRestoresIt(string part, string method, string begin)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekFlightGhostPositioner." + part + ".cs");
            string body = EntryBody(SourceScanText.StripCSharpComments(
                SourceTextCache.ReadAllText(Path.GetFullPath(path))), "void IGhostPositioner." + method);
            int save = body.IndexOf("savedBodyFixedShiftSeconds = activeBodyFixedShiftSeconds;", StringComparison.Ordinal);
            int open = body.IndexOf("activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;", StringComparison.Ordinal);
            int turn = body.IndexOf(begin, StringComparison.Ordinal);
            int guard = body.LastIndexOf("finally", StringComparison.Ordinal);
            int restore = body.IndexOf("activeBodyFixedShiftSeconds = savedBodyFixedShiftSeconds;", StringComparison.Ordinal);
            Assert.True(save >= 0 && open > save, "the entry does not open the stamped shift");
            Assert.True(turn >= 0 && guard > open && guard > turn, "the placement is outside the scope");
            Assert.True(restore > guard, "the shift is not restored in the finally block");
        }

        private static string Positioner(string part) => SourceScanText.StripCSharpComments(
            SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers",
                "ParsekFlightGhostPositioner." + part + ".cs"))));

        [Fact]
        public void TailAnchorAndWorldPositionReads_TakeTheStampedShift()
        {
            string tailAnchor = EntryBody(Positioner("OrbitTailContinuity"), "bool TryResolvePredictedOrbitTailContinuityAnchorWorldPosition(");
            Assert.Equal(2, tailAnchor.Split(new[] { "turnBack.BodyFixedShiftFor(lastPoint.bodyName)" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("turnBack.AnchoredBodyFixedShiftFor(", tailAnchor);
            string world = Positioner("WorldPosition");
            // Four sample reads: checkpoint frames, Absolute, flat points, a landing-turned window's.
            Assert.Equal(4, world.Split(new[] { "worldPos, knobShift);" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("turnBack.KnobShiftSeconds = knobShift;", world);
            Assert.Equal(2, world.Split(new[] { "double knobShift = GhostPlaybackLogic.ResolveReadKnobShiftSeconds(" },
                StringSplitOptions.None).Length - 1);
            Assert.Contains("turnBack.AnchoredBodyFixedShiftFor(anchorRecordingId, bodyName)", world);
        }

        private static string EntryBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = source.IndexOf('{', at), depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        // ---- debris drawn beside a retimed member ----

        // Reads the shift the placed ghost carries, then leaves the frame before any mesh work.
        private sealed class ShiftProbe : IGhostPositioner
        {
            public readonly List<double> Shifts = new List<double>();
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state,
                IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
            {
                Shifts.Add(state.bodyFixedShiftSeconds);
                throw new OperationCanceledException();
            }
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
        }

        [Theory]
        [InlineData(true, 7150.0, 1, 1000.0)]  // the parent is stamped 1000 s past the added laps
        [InlineData(true, 5050.0, 1, 0.0)]     // and nothing before them
        [InlineData(false, 6150.0, 2, 0.0)]    // nor without a retimed coast; a stale stamp is cleared
        public void EngineStampsLoopSyncedDebris_WithItsParentsKnob(
            bool withKnob, double liveUT, long cycle, double wantShift)
        {
            var probe = new ShiftProbe();
            var engine = new GhostPlaybackEngine(probe);
            engine.SetLoopUnits(Units(withKnob));
            var trajs = new List<IPlaybackTrajectory>();
            for (int k = 0; k < 4; k++)
            {
                var t = new MockTrajectory { RecordingId = "m" + k, VesselName = "m" + k, IsDebris = k == Debris }
                    .WithTimeRange(0, 2000);
                if (k == Debris) t.LoopSyncParentIdx = Ship;
                trajs.Add(t);
            }
            var state = new GhostPlaybackState { vesselName = "m3", loopCycleIndex = cycle, bodyFixedShiftSeconds = 77.0 };
            engine.ghostStates[Debris] = state;
            bool active = false;
            var ctx = new FrameContext
            {
                currentUT = liveUT, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1,
                autoLoopIntervalSeconds = 30,
            };
            try
            {
                engine.TryUpdateLoopSyncedDebris(Debris, trajs[Debris], default(TrajectoryPlaybackFlags), ctx,
                    trajs, false, false, 0.0, true, ref state, ref active);
            }
            catch (OperationCanceledException) { }
            Assert.Equal(wantShift, Assert.Single(probe.Shifts), 6);
        }
    }
}
