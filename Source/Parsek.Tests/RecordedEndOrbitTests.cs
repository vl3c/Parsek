using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship committed with a predicted ending and flown on later keeps the terminal orbit of that dropped
    /// prediction, an orbit round another body it would have reached long after the piece ends (todo
    /// CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION). The flights here are made up: a piece that ends on a Mun
    /// flyby with a stored end orbit round the Sun.
    /// </summary>
    [Collection("Sequential")]
    public class RecordedEndOrbitTests : IDisposable
    {
        private const double End = 3402912.0;
        private const string Guid = "cccccccc-0000-0000-0000-00000000000c";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();

        public RecordedEndOrbitTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        internal static UnrecordedCoastBridge.BridgeBody? MunOnly(string name) => name != "Mun"
            ? (UnrecordedCoastBridge.BridgeBody?)null
            : new UnrecordedCoastBridge.BridgeBody
            {
                Rotation = UnrecordedCoastBridgeTests.MunRotation(),
                InverseRotThresholdAltitude = 60000.0,
            };

        private static OrbitSegment Flyby(double start, double end, double epoch = 3401000.0) => new OrbitSegment
        {
            bodyName = "Mun", startUT = start, endUT = end, epoch = epoch,
            semiMajorAxis = -400000.0, eccentricity = 1.8, inclination = 12.0,
        };

        /// <summary>A piece whose end is a Mun flyby and whose stored end is the Sun orbit of a dropped prediction.</summary>
        internal static Recording FlybyPiece(double segmentEnd = End)
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended("piece", 3400000.0, End, Guid);
            rec.TerminalPredicted = true;
            rec.TerminalOrbitBody = "Sun";
            rec.TerminalOrbitSemiMajorAxis = 1.5e10;
            rec.TerminalOrbitEccentricity = 0.2;
            rec.TerminalOrbitEpoch = End + 90000.0;
            rec.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            rec.EndpointBodyName = "Sun";
            rec.OrbitSegments.Clear();
            rec.OrbitSegments.Add(Flyby(3400000.0, segmentEnd));
            return rec;
        }

        internal static void AddEndFrames(Recording rec, SegmentEnvironment environment = SegmentEnvironment.ExoBallistic)
        {
            rec.TrackSections.Add(new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute,
                startUT = 3402861.84, endUT = End,
                frames = new List<TrajectoryPoint>
                {
                    MunFrame(3402910.581772842, -0.1937355567636205, -166.80954857763305, 31191.073719571054,
                        179.988083f, -0.247608349f, -489.176117f),
                    MunFrame(3402911.9617728433, -0.19381380702450773, -166.63129473656784, 31197.584694385732,
                        181.498489f, -0.241920322f, -488.6015f),
                },
            });
        }

        private static TrajectoryPoint MunFrame(double ut, double lat, double lon, double alt, float vx, float vy, float vz)
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Mun",
                rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f),
                velocity = new UnityEngine.Vector3(vx, vy, vz),
                recordedGroundClearance = double.NaN,
            };

        // catches: a probe drawn on an orbit round the Sun while it flies past a moon.
        [Fact]
        public void CoastAndEndOrbit_AreTheFlybyThePieceEndsOn_NotTheDroppedPredictionsSunOrbit()
        {
            Recording rec = FlybyPiece();

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out OrbitSegment coast, out bool encode, out string source, bodiesForEndConic: MunOnly));
            Assert.Equal("Mun", coast.bodyName);
            Assert.Equal(-400000.0, coast.semiMajorAxis);
            Assert.False(encode);
            Assert.Equal(RecordedEndOrbit.SourceSegment, source);

            Assert.True(ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(rec, End + 10.0,
                out OrbitSegment held, out _, out _));
            Assert.Equal("Mun", held.bodyName);
        }

        [Fact]
        public void MapIcon_TakesTheFlyby_NotTheStoredSunOrbit()
        {
            Recording rec = FlybyPiece();

            Assert.True(GhostMapPresence.TryResolveGhostProtoOrbitSeed(rec, out _, out double ecc, out double sma,
                out _, out _, out _, out double epoch, out string body));
            Assert.Equal("Mun", body);
            Assert.Equal(-400000.0, sma);
            Assert.Equal(1.8, ecc);
            Assert.Equal(3401000.0, epoch);

            // Only a point left, and no orbit to be had from it: no icon rather than one round the Sun.
            rec.OrbitSegments.Clear();
            rec.Points.Add(new TrajectoryPoint { ut = End, bodyName = "Mun", recordedGroundClearance = double.NaN });
            Assert.False(GhostMapPresence.TryResolveGhostProtoOrbitSeed(rec, out _, out _, out _,
                out _, out _, out _, out _, out _));
        }

        [Theory]
        // terminal body, seconds after the end, expected
        [InlineData("Sun", 90000.0, true)]
        [InlineData("Sun", 30.0, true)]
        [InlineData("Sun", 0.5, false)]      // captured with the last sample
        [InlineData("Sun", -500.0, false)]
        [InlineData("Mun", 30.0, false)]     // a capture at the commit
        [InlineData("Mun", 61.0, true)]
        [InlineData(null, 90000.0, false)]
        [InlineData("Sun", double.NaN, false)]
        public void StoredOrbitIsPastEnd_TruthTable(string body, double late, bool expected)
        {
            Recording rec = FlybyPiece();
            rec.TerminalOrbitBody = body;
            rec.TerminalOrbitEpoch = End + late;
            Assert.Equal(expected, RecordedEndOrbit.StoredOrbitIsPastEnd(rec));
        }

        [Fact]
        public void LastRecordedBody_IsTheLaterOfPointAndSegment()
        {
            Recording rec = FlybyPiece(segmentEnd: End - 100.0);
            Assert.Equal("Mun", RecordedEndOrbit.LastRecordedBody(rec));
            rec.Points.Add(new TrajectoryPoint { ut = End, bodyName = "Kerbin", recordedGroundClearance = double.NaN });
            Assert.Equal("Kerbin", RecordedEndOrbit.LastRecordedBody(rec));
            rec.OrbitSegments.Add(Flyby(End - 1.0, End));
            Assert.Equal("Mun", RecordedEndOrbit.LastRecordedBody(rec));
            Assert.Null(RecordedEndOrbit.LastRecordedBody(new Recording()));
        }

        [Fact]
        public void ABurnAfterTheLastSegment_TakesTheConicOfTheLastFrames()
        {
            Recording rec = FlybyPiece(segmentEnd: 3402000.0);
            AddEndFrames(rec);

            Assert.True(RecordedEndOrbit.TryBuild(rec, out OrbitSegment built, out bool encode, out string source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceFrames, source);
            Assert.Equal("Mun", built.bodyName);
            Assert.True(encode);

            // The same orbit stored as a segment that stops short of the end is exact, so it wins,
            OrbitSegment stored = built;
            stored.startUT = 3401000.0;
            stored.endUT = 3402000.0;
            rec.OrbitSegments[0] = stored;
            Assert.True(RecordedEndOrbit.TryBuild(rec, out _, out _, out source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceLastSegment, source);

            // and so does a stored end orbit round the same body that the frames still fly.
            rec.OrbitSegments[0] = Flyby(3400000.0, 3402000.0);
            SetTerminal(rec, built);
            Assert.True(RecordedEndOrbit.TryBuild(rec, out OrbitSegment terminal, out _, out source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceTerminal, source);
            Assert.Equal(built.semiMajorAxis, terminal.semiMajorAxis);

            // One that differs from the frames is a prediction with a burn in it.
            rec.TerminalOrbitMeanAnomalyAtEpoch += 0.2;
            Assert.True(RecordedEndOrbit.TryBuild(rec, out _, out _, out source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceFrames, source);
        }

        // catches: a stage kept for days on its orbit from before a probe pushed off it (0.12 m/s, 36 km off).
        [Theory]
        [InlineData(0.12, RecordedEndOrbit.SourceFrames)]
        [InlineData(-0.12, RecordedEndOrbit.SourceFrames)]
        [InlineData(0.001, RecordedEndOrbit.SourceLastSegment)]
        public void APushAfterTheLastSegment_TakesTheConicOfTheLastFrames(double fasterBy, string expected)
        {
            Recording rec = FlybyPiece(segmentEnd: 3402000.0);
            AddEndFrames(rec);
            Assert.True(RecordedEndOrbit.TryBuild(rec, out OrbitSegment flown, out _, out _, MunOnly));
            double mu = MunOnly("Mun").Value.Rotation.GravParameter;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(flown, mu,
                out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(End, out Vector3d position, out Vector3d velocity);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(position,
                velocity * (1.0 + fasterBy / velocity.magnitude), mu, End, out orbit));
            rec.OrbitSegments[0] = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Mun", 3401000.0, 3402000.0);

            Assert.True(RecordedEndOrbit.TryBuild(rec, out OrbitSegment built, out _, out string source, MunOnly));
            Assert.Equal(expected, source);
            if (expected == RecordedEndOrbit.SourceFrames)
                Assert.Equal(flown.semiMajorAxis, built.semiMajorAxis, 3);
        }

        [Fact]
        public void WithoutUsableFrames_TheLastSegmentCountsUnlessTheOrbitChangedAfterIt()
        {
            Recording rec = FlybyPiece(segmentEnd: 3402000.0);
            Assert.True(RecordedEndOrbit.TryBuild(rec, out OrbitSegment built, out bool encode, out string source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceLastSegment, source);
            Assert.Equal(-400000.0, built.semiMajorAxis);
            Assert.True(encode);

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute,
                startUT = 3402100.0, endUT = 3402200.0, frames = new List<TrajectoryPoint>(),
            });
            Assert.False(RecordedEndOrbit.TryBuild(rec, out _, out encode, out source, MunOnly));
            Assert.False(encode);
            Assert.StartsWith(RecordedEndOrbit.DeclineNoOrbit, source);
        }

        // catches: a good seed from the last frames swapped for the stored orbit from before the burn.
        [Fact]
        public void TailSeed_IsReplacedByTheRecordedEnd_ButNeverByAnOrbitFromBeforeTheBurn()
        {
            Recording rec = FlybyPiece(segmentEnd: 3402000.0);
            AddEndFrames(rec);
            rec.TerminalOrbitBody = "Mun";
            rec.TerminalOrbitSemiMajorAxis = 260000.0;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitEpoch = 3402000.0;
            rec.TrackSections.Insert(0, new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute,
                startUT = 3402800.0, endUT = 3402861.84, frames = new List<TrajectoryPoint>(),
            });
            const string tail = VesselSpawner.TerminalOrbitSeedTrajectoryTail;

            Assert.True(ParsekPlaybackPolicy.TryReplaceTailSeed(rec, tail, out OrbitSegment built, out _,
                out string source, MunOnly));
            Assert.Equal(RecordedEndOrbit.SourceFrames, source);
            Assert.NotEqual(260000.0, built.semiMajorAxis);
            Assert.False(ParsekPlaybackPolicy.TryReplaceTailSeed(rec, "terminal-orbit", out _, out _, out _, MunOnly));

            // The last frame too long before the end to build on: the seed stays.
            rec.ExplicitEndUT = End + 9.0;
            Assert.False(ParsekPlaybackPolicy.TryReplaceTailSeed(rec, tail, out built, out _, out source, MunOnly));
            Assert.StartsWith(RecordedEndOrbit.DeclineNoOrbit, source);
            Assert.Null(built.bodyName);
        }

        [Fact]
        public void TwoRecordingsThatBeginTogether_TheOneThatFliesOnTakesOver()
        {
            Recording tip = ContinuationCoastSwitchChildTests.Ended("tip", 100, 200, Guid);
            Recording oneSample = ContinuationCoastSwitchChildTests.Ended("one-sample", 800, 800, Guid);
            Recording fliesOn = ContinuationCoastSwitchChildTests.Ended("flies-on", 800, 900, Guid);
            tip.TerminalSpawnSupersededByRecordingId = fliesOn.RecordingId;

            foreach (var committed in new[]
                     { new List<Recording> { tip, oneSample, fliesOn }, new List<Recording> { tip, fliesOn, oneSample } })
            {
                ContinuationTakeover takeover = GhostCommNetMath.ResolveContinuationTakeover(
                    tip, committed, null, null, out Recording carrier);
                Assert.Equal(ContinuationTakeoverKind.HoldUntil, takeover.Kind);
                Assert.Same(fliesOn, carrier);
            }
        }

        [Theory]
        // waited, last ask, now, due
        [InlineData(float.NaN, float.NaN, 10f, false)]
        [InlineData(0.9f, float.NaN, 10f, false)]
        [InlineData(1f, float.NaN, 10f, true)]
        [InlineData(1.5f, 9.5f, 10f, false)]
        [InlineData(2f, 9f, 10f, true)]
        public void IsTakeoverBuildDue_TruthTable(float waited, float last, float now, bool due)
        {
            Assert.Equal(due, ParsekPlaybackPolicy.IsTakeoverBuildDue(waited, last, now));
        }

        // catches: a watch left on the ended ghost because the next one's visuals were unloaded for being far from it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NextGhostNeverDrawn_AWatchedCoastBuildsItAndHandsOverOnce(bool watched)
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 430, 500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            double ut = 200.5;
            float now = 10f;
            var builds = new List<int>();
            GhostPlaybackEngine engine = ContinuationCoastSwitchChildTests.MakeEngine();
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => now, () => watched ? fi : -1, calls, () => false);
            policy.BuildWatchedTakeoverOverrideForTesting = i =>
            {
                builds.Add(i);
                return builds.Count >= 2;
            };
            engine.RunPastEndFrameTailForTesting(fi, first, new TrajectoryPlaybackFlags
            {
                recordingId = "a", isMidChain = true, chainEndUT = next.EndUT,
            }, ut, queueCompletion: true);

            ut = 430.1;
            policy.UpdateContinuationCoasts();
            Assert.Empty(builds);
            now = 11.1f;
            policy.UpdateContinuationCoasts();
            now = 11.5f;
            policy.UpdateContinuationCoasts();
            Assert.Equal(watched ? 1 : 0, builds.Count);
            Assert.DoesNotContain("transfer:" + ni, calls);
            now = 12.2f;
            policy.UpdateContinuationCoasts();
            policy.UpdateContinuationCoasts();

            Assert.Equal(watched ? new[] { ni, ni } : new int[0], builds);
            Assert.Equal(watched ? 1 : 0, calls.Count(c => c == "transfer:" + ni));
            Assert.DoesNotContain("exit-watch", calls);
            Assert.Equal(!watched, policy.continuationCoasts.ContainsKey("a"));
            Assert.Equal(watched, logLines.Any(l => l.Contains("[Policy]")
                && l.Contains("Watched coast loads the later recording's ghost for the hand-over")));
        }

        private static void SetTerminal(Recording rec, OrbitSegment orbit)
        {
            rec.TerminalOrbitBody = orbit.bodyName;
            rec.TerminalOrbitInclination = orbit.inclination;
            rec.TerminalOrbitEccentricity = orbit.eccentricity;
            rec.TerminalOrbitSemiMajorAxis = orbit.semiMajorAxis;
            rec.TerminalOrbitLAN = orbit.longitudeOfAscendingNode;
            rec.TerminalOrbitArgumentOfPeriapsis = orbit.argumentOfPeriapsis;
            rec.TerminalOrbitMeanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
            rec.TerminalOrbitEpoch = orbit.epoch;
        }

        private static Recording Piece(string id, double start, double end, int chainIndex)
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, Guid);
            rec.ChainId = "chain";
            rec.ChainIndex = chainIndex;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static int IndexOf(Recording rec) => RecordingStore.CommittedRecordings.ToList().IndexOf(rec);
    }
}
