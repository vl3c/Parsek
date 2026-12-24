using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling R4b on the map path (todo LOOP-FALL-KSC-TS-SINGLE-COPY, option A): the plain
    /// icon resolver (<see cref="GhostMapPlacementResolver"/>, read by the flight map marker, the
    /// Tracking Station marker and the icon pass off the polyline) turns a loop replay of a
    /// predicted path that ends on the ground with the planet, by the same shift the flight
    /// positioner and the Space Center ghost use. A non-loop or zero-offset placement, an
    /// orbiting tail and every sample placement are unchanged, bit for bit.
    /// </summary>
    [Collection("Sequential")]
    public class LoopFallMapPlacementTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double R = 700000.0;
        private readonly List<string> logLines = new List<string>();

        public LoopFallMapPlacementTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- fixtures ----

        private static OrbitSegment KerbinCircular(double startUT, double endUT, bool predicted = true)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = "Kerbin",
                semiMajorAxis = R,
                eccentricity = 0.0,
                inclination = 30.0,
                isPredicted = predicted,
            };
        }

        private static TrajectoryPoint Pt(double ut, double lat, double lon, double alt)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                bodyName = "Kerbin", rotation = Quaternion.identity
            };
        }

        /// <summary>Points to 200, a predicted coast from <paramref name="tailStartUT"/> to 300.</summary>
        private static Recording Crash(
            TerminalState terminal = TerminalState.Destroyed, double tailStartUT = 200.0)
        {
            var rec = new Recording
            {
                RecordingId = "loop-crash",
                VesselName = "LoopCrash",
                TerminalStateValue = terminal,
                ExplicitEndUT = 300.0,
            };
            rec.Points.Add(Pt(190.0, 1.0, 2.0, 59000.0));
            rec.Points.Add(Pt(200.0, 3.0, 4.0, 60000.0));
            rec.OrbitSegments.Add(KerbinCircular(tailStartUT, 300.0));
            return rec;
        }

        private static LoopTurnBack Loop(double replayOffsetSeconds)
        {
            // Kerbin is surface-coupled for the set (the member crashes on it): the samples there
            // read the phasing knob, never the turn-back.
            var bodies = new LoopTurnBackBodies(
                new HashSet<string>(StringComparer.Ordinal) { "Kerbin" }, null, null);
            return new LoopTurnBack(replayOffsetSeconds, bodies);
        }

        private static GhostMapPlacementResolver.PlacementPlan PlanAt(Recording rec, double ut)
        {
            int cached = -1;
            return GhostMapPlacementResolver.Plan(rec, ut, ref cached);
        }

        private static Vector3d AtLongitude(double deg)
        {
            double r = deg * Math.PI / 180.0;
            return new Vector3d(Math.Cos(r), 0.0, Math.Sin(r)) * R;
        }

        // A planet turning 1 degree per 100 s of shift, the stock sense: the equator probe at
        // longitude 0 lands at ShiftLongitudeDegrees(0, shift) = -shift / 100 degrees.
        private static GhostMapPlacementResolver.TailTurnLookup FakeTurn(List<double> requested)
        {
            return (CelestialBody body, double shiftSeconds, out GhostPlaybackLogic.TailPlanetTurn turn) =>
            {
                requested.Add(shiftSeconds);
                return GhostPlaybackLogic.TryBuildTailPlanetTurn(
                    new Vector3d(0.0, R, 0.0), AtLongitude(0.0), AtLongitude(-shiftSeconds / 100.0), out turn);
            };
        }

        private static GhostPlaybackLogic.TailPlanetTurn TurnByDegrees(double deg)
        {
            Assert.True(GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0.0, R, 0.0), AtLongitude(0.0), AtLongitude(deg), out var turn));
            return turn;
        }

        private static GhostMapPlacementResolver Resolver(GhostMapPlacementResolver.TailTurnLookup turn)
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, KerbinMu);
            return new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null,
                bodyLookup: name => name == "Kerbin" ? kerbin : null, tailTurnLookup: turn);
        }

        // ---- the decision ----

        [Fact]
        public void ResolveTailTurnSeconds_LoopReplayOfACrashTail_IsTheFlightAndKscShift()
        {
            Recording rec = Crash();
            GhostMapPlacementResolver.PlacementPlan tail = PlanAt(rec, 250.0);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.OrbitTail, tail.Source);

            // Drawn at 250 while the live clock reads 7450: offset 7200 s; the planet turn is the
            // drawn UT minus the live UT, the argument flight and the Space Center pass.
            double seconds = GhostMapPlacementResolver.ResolveTailTurnSeconds(rec, tail, Loop(7200.0));
            Assert.Equal(-7200.0, seconds, 6);
            Assert.Equal(GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                    rec, tail.Segment, isReplay: true, playbackUT: 250.0, currentUT: 7450.0),
                seconds, 6);

            // The same turn every map conic of the tail takes (option B): one shared function, and
            // no phasing knob (the map's body-fixed shift on a fall's own body is 0).
            Assert.Equal(GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                    rec, tail.Segment, 7200.0, Loop(7200.0)),
                seconds, 6);
        }

        [Fact]
        public void ResolveTailTurnSeconds_TheSlideTurnsToo()
        {
            Recording late = Crash(tailStartUT: 290.0);
            GhostMapPlacementResolver.PlacementPlan slide = PlanAt(late, 250.0);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.TailSlide, slide.Source);
            Assert.Equal(-7200.0,
                GhostMapPlacementResolver.ResolveTailTurnSeconds(late, slide, Loop(7200.0)), 6);
        }

        [Fact]
        public void ResolveTailTurnSeconds_NonLoopZeroOffsetOrbitingOrSamples_IsZero()
        {
            Recording rec = Crash();
            GhostMapPlacementResolver.PlacementPlan tail = PlanAt(rec, 250.0);

            // Outside a loop (no turn-back bodies), a zero offset, an offset under the dust floor.
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                rec, tail, default(LoopTurnBack)));
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                rec, tail, new LoopTurnBack(7200.0, null)));
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                rec, tail, Loop(0.0)));
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                rec, tail, Loop(1e-4)));

            // An orbiting tail is never turned.
            Recording orbiting = Crash(TerminalState.Orbiting);
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                orbiting, PlanAt(orbiting, 250.0), Loop(7200.0)));

            // A sample placement keeps its own shift rule.
            GhostMapPlacementResolver.PlacementPlan samples = PlanAt(rec, 195.0);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, samples.Source);
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolveTailTurnSeconds(
                rec, samples, Loop(7200.0)));
        }

        [Fact]
        public void TurnTailSlideEnd_TurnsOffsetAndVelocity_InactiveLeavesThemBitForBit()
        {
            var offset = new Vector3d(123456.789, -2345.6, 654321.0);
            var velocity = new Vector3d(-1200.5, 33.25, 2100.125);

            Vector3d o = offset, v = velocity;
            GhostPlaybackLogic.TurnTailSlideEnd(default(GhostPlaybackLogic.TailPlanetTurn), ref o, ref v);
            Assert.Equal(offset.x, o.x); Assert.Equal(offset.y, o.y); Assert.Equal(offset.z, o.z);
            Assert.Equal(velocity.x, v.x); Assert.Equal(velocity.y, v.y); Assert.Equal(velocity.z, v.z);

            var turn = TurnByDegrees(-72.0);
            GhostPlaybackLogic.TurnTailSlideEnd(turn, ref o, ref v);
            Assert.True((o - (turn.Apply(Vector3d.zero, offset))).magnitude < 1e-6);
            Assert.True((v - GhostPlaybackLogic.RotateAboutAxis(velocity, turn.Axis, turn.AngleRad)).magnitude < 1e-9);
            Assert.Equal(offset.magnitude, o.magnitude, 6);
        }

        // ---- the resolver ----
        //
        // The orbit-tail and slide world placements go through GhostPlaybackLogic's live
        // helpers, whose Unity null test reads a headless body as missing, so the placements
        // themselves are pinned on the pure pieces they compose (the turn, the slide over a
        // turned end) and the shell's wiring by a source gate.

        [Fact]
        public void ResolveLiveTailTurn_AsksTheLookupForDrawnMinusLive_AndLogsTheTurn()
        {
            Recording rec = Crash();
            var requested = new List<double>();
            GhostMapPlacementResolver resolver = Resolver(FakeTurn(requested));
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, KerbinMu);

            GhostPlaybackLogic.TailPlanetTurn turn = resolver.ResolveLiveTailTurn(
                rec, PlanAt(rec, 250.0), 250.0, Loop(1000.0), kerbin);

            // Drawn minus live is -1000 s, which the fake planet maps to the equator probe at
            // +10 degrees: the tail turns east, with the planet.
            Assert.Equal(new List<double> { -1000.0 }, requested);
            Assert.True(turn.Active);
            // AngleRad is about the +y pole by the right-hand rule, so the step from AtLongitude(0)
            // to AtLongitude(10) reads -10 degrees, as the KSC pose test's log reads it.
            Assert.Equal(-10.0, turn.AngleRad * 180.0 / Math.PI, 6);
            Vector3d bodyPos = new Vector3d(5.0, -3.0, 2.0);
            Assert.True((turn.Apply(bodyPos, bodyPos + AtLongitude(20.0)) - (bodyPos + AtLongitude(30.0))).magnitude < 1e-3);
            Assert.Contains(logLines, l => l.Contains("[TrackingStation]")
                && l.Contains("TS marker loop tail turned with the planet") && l.Contains("source=orbit-tail")
                && l.Contains("shiftSeconds=-1000.00") && l.Contains("turnDeg=-10.0000") && l.Contains("resolved=True"));
        }

        [Fact]
        public void ResolveLiveTailTurn_NonLoopZeroOffsetOrbitingOrSamples_IsTheIdentity_AndAsksNothing()
        {
            var requested = new List<double>();
            GhostMapPlacementResolver resolver = Resolver(FakeTurn(requested));
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, KerbinMu);
            Recording crash = Crash();
            Recording orbiting = Crash(TerminalState.Orbiting);

            Assert.False(resolver.ResolveLiveTailTurn(
                crash, PlanAt(crash, 250.0), 250.0, default(LoopTurnBack), kerbin).Active);
            Assert.False(resolver.ResolveLiveTailTurn(
                crash, PlanAt(crash, 250.0), 250.0, Loop(0.0), kerbin).Active);
            Assert.False(resolver.ResolveLiveTailTurn(
                orbiting, PlanAt(orbiting, 250.0), 250.0, Loop(1000.0), kerbin).Active);
            Assert.False(resolver.ResolveLiveTailTurn(
                crash, PlanAt(crash, 195.0), 195.0, Loop(1000.0), kerbin).Active);
            Assert.Empty(requested);
            Assert.DoesNotContain(logLines, l => l.Contains("loop tail turned with the planet"));

            // The identity leaves a world position bit for bit, the orbit-tail case's guarantee.
            var p = new Vector3d(123456.789, -2345.6, 654321.0);
            Vector3d same = default(GhostPlaybackLogic.TailPlanetTurn).Apply(new Vector3d(1.0, 2.0, 3.0), p);
            Assert.Equal(p.x, same.x); Assert.Equal(p.y, same.y); Assert.Equal(p.z, same.z);
        }

        [Fact]
        public void Slide_OverATurnedEnd_EndsOnTheTurnedTailStart_AndStillLeavesTheLastPoint()
        {
            OrbitSegment seg = KerbinCircular(290.0, 400.0);
            Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                seg, KerbinMu, seg.startUT, out Vector3d startOffset, out Vector3d startVelocity));
            Vector3d bodyPos = new Vector3d(1.0e6, 2.0e6, 3.0e6);
            Vector3d last = bodyPos + startOffset.normalized * 660000.0
                + new Vector3d(0.0, 40000.0, 0.0);
            var turn = TurnByDegrees(10.0);

            Vector3d o = startOffset, v = startVelocity;
            GhostPlaybackLogic.TurnTailSlideEnd(turn, ref o, ref v);

            Assert.True(GhostPlaybackLogic.TryComputeTailSlideWorldPosition(
                bodyPos, last, Vector3d.zero, false, 0.0, o, v, 200.0, 290.0, 290.0,
                out Vector3d atEnd, out double endFraction));
            Assert.Equal(1.0, endFraction, 9);
            Vector3d want = turn.Apply(bodyPos, bodyPos + startOffset);
            Assert.True((atEnd - want).magnitude < 1.0, "slide end " + atEnd + " want " + want);
            Assert.True((atEnd - (bodyPos + startOffset)).magnitude > 1000.0);

            Assert.True(GhostPlaybackLogic.TryComputeTailSlideWorldPosition(
                bodyPos, last, Vector3d.zero, false, 0.0, o, v, 200.0, 290.0, 200.0,
                out Vector3d atStart, out _));
            Assert.True((atStart - last).magnitude < 1.0, "slide start " + atStart + " want " + last);
        }

        // ---- the wiring ----

        private static string ReadSource(params string[] parts)
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine(root, System.IO.Path.Combine(parts)));
            string noBlock = System.Text.RegularExpressions.Regex.Replace(
                text, @"/\*.*?\*/", string.Empty, System.Text.RegularExpressions.RegexOptions.Singleline);
            return System.Text.RegularExpressions.Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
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

        [Fact]
        public void TryResolve_TurnsTheOrbitTailAndTheSlideEnd_ThroughTheOneTurn()
        {
            string resolver = ReadSource("Source", "Parsek", "Controllers", "GhostMapPlacementResolver.cs");
            string body = MethodBody(resolver, "internal bool TryResolve(");
            string compact = System.Text.RegularExpressions.Regex.Replace(body, @"\s+", " ");

            Assert.Contains("ResolveLiveTailTurn(rec, plan, ut, turnBack, body)", compact);
            int tailCase = compact.IndexOf("case PlacementSource.OrbitTail:", StringComparison.Ordinal);
            int slideCase = compact.IndexOf("case PlacementSource.TailSlide:", StringComparison.Ordinal);
            Assert.True(tailCase >= 0 && slideCase > tailCase);
            string tail = compact.Substring(tailCase, slideCase - tailCase);
            Assert.Contains("world = tailTurn.Apply(body.position, world);", tail);
            int slideEnd = compact.IndexOf("break;", slideCase, StringComparison.Ordinal);
            string slide = compact.Substring(slideCase, slideEnd - slideCase);
            Assert.Contains("ut, shift, out world, tailTurn)", slide);

            string live = MethodBody(resolver, "internal GhostPlaybackLogic.TailPlanetTurn ResolveLiveTailTurn(");
            Assert.Contains("ResolveTailTurnSeconds(rec, plan, turnBack)", live);
            string decide = MethodBody(resolver, "internal static double ResolveTailTurnSeconds(");
            Assert.Contains("GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(", decide);
            Assert.DoesNotContain("knob", decide);
            Assert.Contains("GhostPlaybackLogic.TryResolveTailPlanetTurn(body, turnSeconds, out turn)", live);

            string tailPosition = ReadSource("Source", "Parsek", "Ghost", "GhostPlaybackLogic.TailPosition.cs");
            string slideHelper = MethodBody(tailPosition, "internal static bool TryGetTailSlideWorldPosition(");
            int turnAt = slideHelper.IndexOf("TurnTailSlideEnd(tailTurn, ref startOffset, ref startVelocity);", StringComparison.Ordinal);
            int slideAt = slideHelper.IndexOf("TryComputeTailSlideWorldPosition(", StringComparison.Ordinal);
            Assert.True(turnAt >= 0 && slideAt > turnAt, "the slide end is turned before the slide is computed");
        }

        // ---- the flight map's per-launch overlap copies (todo LOOP-MAP-FLIGHT-OVERLAP-MARKER-UNTURNED) ----

        // The resolver's tail helpers read a headless body as missing (see above), so the cell
        // reads what the copy's placement asked the planet turn for: the turn the Tracking
        // Station's overlap marker asks for, where the unturned call asked for none.
        [Fact]
        public void FlightOverlapCopy_OnALoopedCrashTail_AsksForTheTrackingStationsTurn()
        {
            Recording rec = Crash();
            var committed = new List<Recording> { rec };
            var requested = new List<double>();
            GhostMapPlacementResolver resolver = Resolver(FakeTurn(requested));
            var cache = new LoopTurnBackBodiesCache();
            cache.BeginFrame();

            // The copy's head is drawn at 250 while the live clock reads 7450.
            int cached = -1;
            ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(
                resolver, committed, 0, 250.0, 7450.0, GhostPlaybackLogic.LoopUnitSet.Empty, cache,
                ref cached, out GhostMapPlacementResolver.GhostMapPlacement flight, GhostPlaybackLogic.PrimaryCopyCycle);
            Assert.Equal(new List<double> { -7200.0 }, requested);
            Assert.Contains(logLines, l => l.Contains("[TrackingStation]")
                && l.Contains("loop tail turned with the planet") && l.Contains("rec=loop-crash")
                && l.Contains("shiftSeconds=-7200.00"));

            // The Tracking Station's overlap marker: the same resolver with the turn-back of the
            // sample seam's offset asks for the same turn and lands on the same answer.
            requested.Clear();
            LoopTurnBack tsTurnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                0, 7450.0, 250.0, committed, GhostPlaybackLogic.LoopUnitSet.Empty, cache);
            Assert.True(tsTurnBack.IsActive);
            int tsCached = -1;
            resolver.TryResolve(rec, 0, 250.0, 0.0, ref tsCached,
                out GhostMapPlacementResolver.GhostMapPlacement ts, tsTurnBack);
            Assert.Equal(new List<double> { -7200.0 }, requested);
            Assert.Equal(ts.Source, flight.Source);
            Assert.Equal(ts.Refusal, flight.Refusal);
            Assert.Equal(ts.WorldPos.x, flight.WorldPos.x);
            Assert.Equal(ts.WorldPos.y, flight.WorldPos.y);
            Assert.Equal(ts.WorldPos.z, flight.WorldPos.z);

            // The call the flight copy made before (no turn-back) asks for no turn.
            requested.Clear();
            int plainCached = -1;
            resolver.TryResolve(rec, 0, 250.0, 0.0, ref plainCached, out _);
            Assert.Empty(requested);

            // A copy on the live clock (no offset) is not turned either.
            int liveCached = -1;
            ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(
                resolver, committed, 0, 250.0, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty, cache,
                ref liveCached, out _, GhostPlaybackLogic.PrimaryCopyCycle);
            Assert.Empty(requested);

            // No recording at the index: refused, nothing asked.
            int missingCached = -1;
            Assert.False(ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(
                resolver, committed, 3, 250.0, 7450.0, GhostPlaybackLogic.LoopUnitSet.Empty, cache,
                ref missingCached, out GhostMapPlacementResolver.GhostMapPlacement missing, GhostPlaybackLogic.PrimaryCopyCycle));
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RecordingNull, missing.Refusal);
            Assert.Empty(requested);
        }

        [Fact]
        public void FlightOverlapMarker_ResolvesItsHeadThroughTheTurnedHelper_AtTheLiveUT()
        {
            string markers = ReadSource("Source", "Parsek", "Controllers", "ParsekFlightMapMarkers.cs");
            string draw = System.Text.RegularExpressions.Regex.Replace(
                MethodBody(markers, "private bool DrawOneOverlapInstanceMarker("), @"\s+", " ");
            Assert.Contains("TryResolveOverlapInstanceHead( placementResolver, committed, recordingIndex, headUT, currentUT,", draw);
            Assert.DoesNotContain("TryComputeGhostWorldPosition(", draw);
            string helper = System.Text.RegularExpressions.Regex.Replace(
                MethodBody(markers, "internal static bool TryResolveOverlapInstanceHead("), @"\s+", " ");
            Assert.Contains("GhostPlaybackLogic.ResolveSampleLoopTurnBack( recordingIndex, liveUT, headUT, committed, units, turnBackCache)", helper);

            // Both overlap call sites hand the frame's live UT over.
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(
                System.Text.RegularExpressions.Regex.Replace(markers, @"\s+", " "),
                @"DrawOneOverlapInstanceMarker\( ?kvp\.Key, committed, \w+, \w+, currentUT\)").Count);

            // The Tracking Station's twin turns its copy by the same call.
            string ts = System.Text.RegularExpressions.Regex.Replace(
                MethodBody(ReadSource("Source", "Parsek", "Controllers", "ParsekTrackingStation.cs"),
                    "private bool DrawOneTsOverlapInstanceMarker("), @"\s+", " ");
            Assert.Contains("GhostPlaybackLogic.ResolveSampleLoopTurnBack( recordingIndex, currentUT, headUT, committed,", ts);
        }
    }
}
