using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling R4b on the map's conics (todo LOOP-FALL-KSC-TS-SINGLE-COPY, option B): every
    /// display <c>Orbit</c> the map builds from a looped ground-ending predicted segment is
    /// seeded from a copy whose node longitude is shifted like a body-fixed longitude
    /// (<see cref="GhostPlaybackLogic.TurnMapTailSegment(IPlaybackTrajectory, OrbitSegment, double, CelestialBody, string, LoopTurnBack)"/>),
    /// which is the same rigid turn with the planet the flight ghost, the Space Center ghost and
    /// the plain map marker apply (<see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/>).
    /// A non-loop replay, a recorded conic, an orbiting tail and a tail that changes body keep the
    /// raw segment, bit for bit.
    /// </summary>
    [Collection("Sequential")]
    public class LoopFallMapConicTurnTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double RotationPeriodSeconds = 36000.0; // 1 degree per 100 s
        private const double R = 600000.0;
        private readonly List<string> logLines = new List<string>();

        public LoopFallMapConicTurnTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => RotationPeriodSeconds;
        }

        public void Dispose()
        {
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- fixtures ----

        private static CelestialBody FakeBody()
        {
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        /// <summary>An inclined, eccentric Kerbin descent conic (periapsis under the ground).</summary>
        private static OrbitSegment Fall(double startUT, double endUT, bool predicted = true,
            string body = "Kerbin")
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = body,
                semiMajorAxis = 640000.0,
                eccentricity = 0.12,
                inclination = 37.5,
                longitudeOfAscendingNode = 3.25,
                argumentOfPeriapsis = 71.0,
                meanAnomalyAtEpoch = 2.6,
                epoch = startUT,
                isPredicted = predicted,
            };
        }

        private static Recording Crash(TerminalState terminal = TerminalState.Destroyed)
        {
            var rec = new Recording
            {
                RecordingId = "loop-fall-conic",
                VesselName = "LoopFall",
                TerminalStateValue = terminal,
                ExplicitEndUT = 400.0,
            };
            rec.OrbitSegments.Add(Fall(100.0, 200.0, predicted: false));
            rec.OrbitSegments.Add(Fall(200.0, 400.0));
            return rec;
        }

        private static Vector3d AtLongitude(double deg)
        {
            double r = deg * Math.PI / 180.0;
            return new Vector3d(Math.Cos(r), 0.0, Math.Sin(r)) * R;
        }

        /// <summary>
        /// The turn <see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/> builds on a body
        /// whose local frame is the world frame (pole on +y, longitude 0 on +x, 90 on +z, the
        /// stock <c>GetRelSurfaceNVector</c> layout): the equator point at longitude 0 carried to
        /// <c>ShiftLongitudeDegrees(0, s)</c>.
        /// </summary>
        private static GhostPlaybackLogic.TailPlanetTurn FlightTurn(double turnSeconds, CelestialBody body)
        {
            Assert.True(GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0.0, R, 0.0), AtLongitude(0.0),
                AtLongitude(TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, turnSeconds, body)),
                out var turn));
            return turn;
        }

        private static void AssertBitIdentical(OrbitSegment expected, OrbitSegment actual)
        {
            Assert.Equal(expected.longitudeOfAscendingNode, actual.longitudeOfAscendingNode);
            Assert.Equal(expected.inclination, actual.inclination);
            Assert.Equal(expected.eccentricity, actual.eccentricity);
            Assert.Equal(expected.semiMajorAxis, actual.semiMajorAxis);
            Assert.Equal(expected.argumentOfPeriapsis, actual.argumentOfPeriapsis);
            Assert.Equal(expected.meanAnomalyAtEpoch, actual.meanAnomalyAtEpoch);
            Assert.Equal(expected.epoch, actual.epoch);
            Assert.Equal(expected.startUT, actual.startUT);
            Assert.Equal(expected.endUT, actual.endUT);
        }

        // ---- the sign: a shifted node is the flight's rigid turn ----

        [Theory]
        [InlineData(-1000.0)]   // a replay 1000 s behind the live clock: 10 degrees east
        [InlineData(-7200.0)]
        [InlineData(-35950.0)]  // nearly a whole turn
        [InlineData(2500.0)]    // a drawn UT ahead of the live one turns west
        public void TurnedConic_IsTheFlightRigidTurnOfTheRawConic(double turnSeconds)
        {
            CelestialBody body = FakeBody();
            OrbitSegment raw = Fall(200.0, 400.0);
            OrbitSegment turned = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, turnSeconds, body);
            GhostPlaybackLogic.TailPlanetTurn turn = FlightTurn(turnSeconds, body);
            Assert.True(turn.Active);

            for (double ut = 200.0; ut <= 400.0; ut += 25.0)
            {
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    raw, KerbinMu, ut, out Vector3d rawPos, out Vector3d rawVel));
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    turned, KerbinMu, ut, out Vector3d turnedPos, out Vector3d turnedVel));
                Vector3d want = turn.Apply(Vector3d.zero, rawPos);
                Vector3d wantVel = GhostPlaybackLogic.RotateAboutAxis(rawVel, turn.Axis, turn.AngleRad);
                Assert.True((turnedPos - want).magnitude < 1e-3,
                    "ut=" + ut + " turned " + turnedPos + " want " + want);
                Assert.True((turnedVel - wantVel).magnitude < 1e-6,
                    "ut=" + ut + " velocity " + turnedVel + " want " + wantVel);
                // A turn and not a no-op: the rotated point moved.
                Assert.True((turnedPos - rawPos).magnitude > 1.0);
            }

            // Only the node moved, into [0, 360).
            Assert.InRange(turned.longitudeOfAscendingNode, 0.0, 360.0);
            Assert.Equal(raw.inclination, turned.inclination);
            Assert.Equal(raw.argumentOfPeriapsis, turned.argumentOfPeriapsis);
            Assert.Equal(raw.meanAnomalyAtEpoch, turned.meanAnomalyAtEpoch);
            Assert.Equal(raw.epoch, turned.epoch);
            Assert.Equal(raw.startUT, turned.startUT);
            Assert.Equal(raw.endUT, turned.endUT);
        }

        [Fact]
        public void ABehindReplay_TurnsTheNodeEast_TheSenseOfTheSpin()
        {
            CelestialBody body = FakeBody();
            OrbitSegment turned = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(Fall(200.0, 400.0), -1000.0, body);
            // 1000 s of a 36000 s day is 10 degrees; the node moves from 3.25 to 13.25.
            Assert.Equal(13.25, turned.longitudeOfAscendingNode, 9);
        }

        [Fact]
        public void TurnOrbitSegmentWithPlanet_ZeroOrNonFiniteTurn_IsTheSegmentBitForBit()
        {
            CelestialBody body = FakeBody();
            OrbitSegment raw = Fall(200.0, 400.0);
            AssertBitIdentical(raw, GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, 0.0, body));
            AssertBitIdentical(raw, GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, double.NaN, body));
            AssertBitIdentical(raw, GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, double.PositiveInfinity, body));

            // A body with no rotation period gives no angle.
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => 0.0;
            AssertBitIdentical(raw, GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, -1000.0, body));
        }

        // ---- the gate ----

        private static LoopTurnBack SurfaceCoupledLoop(double replayOffsetSeconds)
        {
            var bodies = new LoopTurnBackBodies(
                new HashSet<string>(StringComparer.Ordinal) { "Kerbin" }, null, null);
            return new LoopTurnBack(replayOffsetSeconds, bodies);
        }

        [Fact]
        public void ResolveMapTailPlanetTurnSeconds_LoopReplayOfAFall_IsDrawnMinusLive()
        {
            Recording rec = Crash();
            // Drawn 7200 s behind the live clock: the flight and Space Center argument is
            // playbackUT - currentUT = -7200, and the map's body-fixed shift on the fall's own
            // (surface-coupled) body is 0.
            Assert.Equal(-7200.0,
                GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(rec, rec.OrbitSegments[1], 7200.0), 9);
            Assert.Equal(-7200.0, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                rec, rec.OrbitSegments[1], 7200.0, SurfaceCoupledLoop(7200.0)), 9);
            Assert.Equal(GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                    rec, rec.OrbitSegments[1], isReplay: true, playbackUT: 250.0, currentUT: 7450.0),
                GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(rec, rec.OrbitSegments[1], 7200.0), 9);
            Assert.Equal(0.0, GhostPlaybackLogic.MapBodyFixedShiftSeconds(SurfaceCoupledLoop(7200.0), "Kerbin"));
        }

        [Fact]
        public void TurnMapTailSegment_NonLoopRecordedOrbitingOrOtherBody_IsTheSegmentBitForBit()
        {
            CelestialBody body = FakeBody();
            Recording crash = Crash();
            OrbitSegment tail = crash.OrbitSegments[1];

            // Non-loop: no replay offset, or one under the dust floor.
            AssertBitIdentical(tail, GhostPlaybackLogic.TurnMapTailSegment(crash, tail, 0.0, body, "test"));
            AssertBitIdentical(tail, GhostPlaybackLogic.TurnMapTailSegment(crash, tail, 1e-4, body, "test"));
            AssertBitIdentical(tail, GhostPlaybackLogic.TurnMapTailSegment(crash, tail, double.NaN, body, "test"));
            // No trajectory to read the ending from.
            AssertBitIdentical(tail, GhostPlaybackLogic.TurnMapTailSegment(null, tail, 7200.0, body, "test"));

            // A recorded (non-predicted) conic of the same looped fall.
            OrbitSegment recorded = crash.OrbitSegments[0];
            AssertBitIdentical(recorded, GhostPlaybackLogic.TurnMapTailSegment(crash, recorded, 7200.0, body, "test"));

            // An orbiting tail, and a recovered one.
            Recording orbiting = Crash(TerminalState.Orbiting);
            AssertBitIdentical(orbiting.OrbitSegments[1], GhostPlaybackLogic.TurnMapTailSegment(
                orbiting, orbiting.OrbitSegments[1], 7200.0, body, "test"));
            Recording recovered = Crash(TerminalState.Recovered);
            AssertBitIdentical(recovered.OrbitSegments[1], GhostPlaybackLogic.TurnMapTailSegment(
                recovered, recovered.OrbitSegments[1], 7200.0, body, "test"));

            // A predicted path that changes body: the Kerbin conic before the Mun fall is not turned.
            Recording munFall = Crash();
            munFall.OrbitSegments.Add(Fall(400.0, 600.0, body: "Mun"));
            AssertBitIdentical(munFall.OrbitSegments[1], GhostPlaybackLogic.TurnMapTailSegment(
                munFall, munFall.OrbitSegments[1], 7200.0, body, "test"));

            Assert.DoesNotContain(logLines, l => l.Contains("Map conic turned with the planet"));
        }

        [Fact]
        public void TurnMapTailSegment_LoopReplayOfAFall_TurnsAndLogsTheSite()
        {
            CelestialBody body = FakeBody();
            Recording rec = Crash();
            OrbitSegment tail = rec.OrbitSegments[1];

            OrbitSegment turned = GhostPlaybackLogic.TurnMapTailSegment(
                rec, tail, 1000.0, body, "apply-orbit", out double turnSeconds);
            Assert.Equal(-1000.0, turnSeconds, 9);
            Assert.Equal(13.25, turned.longitudeOfAscendingNode, 9);
            // The caller's segment is never changed.
            Assert.Equal(3.25, rec.OrbitSegments[1].longitudeOfAscendingNode);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map conic turned with the planet (R4b loop tail): site=apply-orbit")
                && l.Contains("rec=loop-fall-conic") && l.Contains("body=Kerbin")
                && l.Contains("turnSeconds=-1000.00") && l.Contains("lan=3.2500->13.2500"));
        }

        // catches: a scene that draws the ship on its next orbit within the rate limit's 5 s printing
        // nothing for it, as V18T's Tracking Station arrival did.
        [Fact]
        public void TurnMapTailSegment_LogsEverySegmentOfARecording()
        {
            CelestialBody body = FakeBody();
            Recording rec = Crash();
            OrbitSegment later = rec.OrbitSegments[1];
            later.startUT += 50.0;
            GhostPlaybackLogic.TurnMapTailSegment(rec, rec.OrbitSegments[1], 1000.0, body, "per-segment");
            GhostPlaybackLogic.TurnMapTailSegment(rec, rec.OrbitSegments[1], 1000.0, body, "per-segment");
            GhostPlaybackLogic.TurnMapTailSegment(rec, later, 1000.0, body, "per-segment");
            Assert.Equal(2, logLines.FindAll(l => l.Contains("site=per-segment")).Count);
        }

        [Fact]
        public void ForwardArcTurnToken_KeysATurnedSet_AndLeavesAnUnturnedKeyAlone()
        {
            const string key = "3,4|-1";
            Assert.Same(key, Parsek.Display.GhostTrajectoryPolylineRenderer.AppendForwardArcTurnToken(key, 0.0));
            Assert.Same(key, Parsek.Display.GhostTrajectoryPolylineRenderer.AppendForwardArcTurnToken(key, double.NaN));
            Assert.Equal("3,4|-1|turn=1000",
                Parsek.Display.GhostTrajectoryPolylineRenderer.AppendForwardArcTurnToken(key, 10.0));
            Assert.NotEqual(
                Parsek.Display.GhostTrajectoryPolylineRenderer.AppendForwardArcTurnToken(key, 10.0),
                Parsek.Display.GhostTrajectoryPolylineRenderer.AppendForwardArcTurnToken(key, 10.02));
        }

        // ---- the wiring: every display Orbit seed routes through the one turn ----

        private static string ReadSource(params string[] parts)
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine(root, System.IO.Path.Combine(parts)));
            string noBlock = Regex.Replace(text, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            string noLine = Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
            return Regex.Replace(noLine, @"\s+", " ");
        }

        private static string MethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = source.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        private static void AssertBefore(string body, string first, string second, string what)
        {
            int a = body.IndexOf(first, StringComparison.Ordinal);
            int b = body.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0, what + ": missing " + first);
            Assert.True(b >= 0, what + ": missing " + second);
            Assert.True(a < b, what + ": " + first + " must come before " + second);
        }

        [Fact]
        public void EveryMapConicSeed_RoutesThroughTheOneTurn()
        {
            // The map vessel's orbit: the per-frame reseed and the creation orbit.
            string life = ReadSource("Source", "Parsek", "Ghost", "GhostMapPresence.ProtoVesselLifecycle.cs");
            string apply = MethodBody(life, "private static void ApplyOrbitToVessel(");
            AssertBefore(apply, "GhostPlaybackLogic.TurnMapTailSegment( traj, segment, loopEpochShiftSeconds, body, \"apply-orbit\", turnBack)",
                "orb.SetOrbit( drawn.inclination,", "ApplyOrbitToVessel");
            Assert.Contains("drawn.longitudeOfAscendingNode,", apply);
            Assert.DoesNotContain("segment.longitudeOfAscendingNode", apply);
            string create = MethodBody(life, "OrbitSegment segment, string logContext, string protoSource = \"visible-segment\", double loopEpochShiftSeconds = 0.0, LoopTurnBack turnBack = default(LoopTurnBack))");
            AssertBefore(create, "\"creation-orbit\", turnBack)", "Orbit orbit = new Orbit( drawn.inclination,", "creation orbit");
            Assert.DoesNotContain("segment.longitudeOfAscendingNode", create);
            string update = MethodBody(life, "internal static void UpdateGhostOrbitForRecording(");
            Assert.Contains("loopEpochShiftSeconds, committedForTurn != null", update);

            // The loop instances pass their recording.
            Assert.Contains("ApplyOrbitToVessel(vessel, segment, logContext, loopEpochShiftSeconds, rec);",
                ReadSource("Source", "Parsek", "Ghost", "GhostMapPresence.OverlapInstances.cs"));
            Assert.Contains("ApplyOrbitToVessel(vessel, segment, logContext, loopEpochShiftSeconds, rec);",
                ReadSource("Source", "Parsek", "Ghost", "GhostMapPresence.OverlapHighWarp.cs"));

            // The Director drive, re-seeded every FixedUpdate.
            string patch = ReadSource("Source", "Parsek", "Patches", "GhostOrbitLinePatch.cs");
            AssertBefore(patch, "GhostMapPresence.TurnDisplayedSegmentForGhost( pid, dirSeg, shift, seedBody, \"director-drive\")",
                "StockConicTreatment.SeedAndDriveLive( orbit, drawnSeg, seedBody, shift, liveDriveUT)", "Director drive");
            Assert.DoesNotContain("SeedAndDriveLive( orbit, dirSeg,", patch);

            // The probe's references are the turned copies; its identity gate stays raw.
            string probe = ReadSource("Source", "Parsek", "MapRender", "MapRenderProbe.cs");
            string lift = MethodBody(probe, "private void CheckUndrivenLift(");
            AssertBefore(lift, "\"probe-undriven-lift\")", "BuildPhaseMatchedReferenceOrbit(seed, seedBody, shift)", "undriven lift");
            string faithful = MethodBody(probe, "internal static FaithfulParitySample ComputeFaithfulOrbitParity(");
            AssertBefore(faithful, "!AreSameConicElements(intendedSeed.Value, covering)", "CoveringAsDrawn(rec, recordingIndex, covering, lookupUT, loopShift, recordedBody, copyCycle)", "faithful gate");
            Assert.Contains("\"probe-faithful\", GhostMapPresence.ResolveMapConicTurnBack(recordingIndex, covering, loopShift))",
                MethodBody(probe, "internal static OrbitSegment CoveringAsDrawn("));
            Assert.Contains("BuildPhaseMatchedReferenceOrbit(drawnCovering, recordedBody, loopShift)", faithful);
            string synth = MethodBody(probe, "private void TrySampleAndEmitSynthesizedConicParity(");
            AssertBefore(synth, "\"probe-synthesized\")", "ComputeSynthesizedConicParity( renderedOrbit, renderedBody, intendedSeg,", "synthesized");

            // The polyline: forward arcs (and their in-place resample source), bridges, anchors, heads.
            string poly = ReadSource("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs");
            string refresh = MethodBody(poly, "private void RefreshForwardArcs(");
            AssertBefore(refresh, "AppendForwardArcTurnToken(cacheKey,", "forwardArcCache.TryGetValue(dictKey, out var existing)", "forward-arc key");
            AssertBefore(refresh, "\"forward-arc\", turnBack)", "orbit = new Orbit(", "forward arc");
            Assert.Contains("sourceSegment = seg,", refresh);
            Assert.Contains("member.rec, chainRunMemberTurnBackScratch[mi]);", poly);
            string bridges = MethodBody(poly, "private int DecideSeamBridges(");
            AssertBefore(bridges, "\"bridge-conic\", segTurnBack)", "sampleSegment = sampleSeg,", "bridge");
            string bridgeSource = ReadSource("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.SeamBridges.cs");
            Assert.Contains("new BridgeConicKey(recordingId, seg, tail, halvings)",
                MethodBody(bridgeSource, "private static Vector3d[] GetBridgeConicSamples("));
            Assert.Contains("System.Math.Round(seg.longitudeOfAscendingNode,",
                MethodBody(bridgeSource, "internal BridgeConicKey("));
            Assert.Contains("BodyFixedTurn turn = GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, bodyName);",
                MethodBody(poly, "private BodyFixedTurn ResolveLegTurnBackSeconds("));

            string anchoring = ReadSource("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.Anchoring.cs");
            string anchor = MethodBody(anchoring, "private static bool TryAnchorLegToConicSeam(");
            Assert.Contains("OrbitSegment drawnBefore = AnchorSeamSegment(rec, segs, beforeIdx, body, turnBack, \"anchor-seam\");", anchor);
            Assert.Contains("TryConicWorldAtUT(drawnBefore, body,", anchor);
            Assert.Contains("double poleTurn = afterAlone ? LegPoleTurnDegrees(rec, anchorSegments, segA, drawnAfter) : LegPoleTurnDegrees(rec, anchorSegments, segB, drawnBefore);", anchor);
            Assert.Contains("OrbitSegment drawnAfter = AnchorSeamSegment(rec, segs, afterIdx, body, turnBack, \"anchor-seam\");", anchor);
            Assert.Contains("TryConicWorldAtUT(drawnAfter, body,", anchor);
            Assert.Contains("TryAnchorLegToConicSeam(rec, leg, body, scaledXform, turnBack, anchorSegments, turnBackSeconds, flownHeadUT);",
                ReadSource("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.LegDraw.cs"));
            string headPublish = ReadSource("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.HeadPublish.cs");
            string head = MethodBody(headPublish, "private static bool TryComputeAnchoredHead(");
            Assert.Contains("OrbitSegment drawnBefore = AnchorSeamSegment(rec, segs, beforeIdx, body, turnBack, \"head-publish\");", head);
            Assert.Contains("TryConicBodyRelativeAtUT(drawnBefore, body,", head);
            Assert.Contains("double poleTurn = afterAlone ? LegPoleTurnDegrees(rec, anchorSegments, segs[afterIdx], drawnAfter) : LegPoleTurnDegrees(rec, anchorSegments, segs[beforeIdx], drawnBefore);", head);
            Assert.Contains("OrbitSegment drawnAfter = AnchorSeamSegment(rec, segs, afterIdx, body, turnBack, \"head-publish\");", head);
            Assert.Contains("TryConicBodyRelativeAtUT(drawnAfter, body,", head);
            // The line and the head agree on which legs are laid on the orbit after them alone.
            foreach (string side in new[] { anchor, head })
                Assert.Contains("bool afterAlone = turnBack.LeavesTheOrbitBefore(leg.startUT, segs[beforeIdx].startUT);", side);
            Assert.Contains("out Vector3d anchored, turnBack, anchorSegments, turnBackSeconds, flownHeadUT))", headPublish);

            // The plain marker (option A) reads the same turn.
            string resolver = ReadSource("Source", "Parsek", "Controllers", "GhostMapPlacementResolver.cs");
            Assert.Contains("GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(",
                MethodBody(resolver, "internal static double ResolveTailTurnSeconds("));
        }

        [Fact]
        public void IdentityComparisons_KeepReadingTheRawSegment()
        {
            // These compare a seed or a cache entry with the RECORDED segment; a turned copy
            // there would read every looped fall as a foreign seed or a new geometry.
            string probe = ReadSource("Source", "Parsek", "MapRender", "MapRenderProbe.cs");
            Assert.DoesNotContain("TurnMapTailSegment", MethodBody(probe, "internal static bool AreSameConicElements("));
            string math = ReadSource("Source", "Parsek", "Trajectory", "TrajectoryMath.cs");
            Assert.DoesNotContain("TurnMapTailSegment", math);
            Assert.DoesNotContain("TurnDisplayedSegmentForGhost", math);
            string driver = ReadSource("Source", "Parsek", "MapRender", "ShadowRenderDriver.cs");
            Assert.DoesNotContain("TurnMapTailSegment", driver);
            Assert.DoesNotContain("TurnDisplayedSegmentForGhost", driver);
        }
    }
}
