using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording that ends in orbit while a later recording of the same vessel owns its
    /// continuation (GhostCommNet's continuation hold, takeover=later-recording-of-vessel)
    /// keeps its ghost coasting on its end orbit until that recording starts; a watch stays on
    /// it and is handed to the later recording. With no owning later recording the end is
    /// today's: a 3 s watch hold, or the ghost destroyed at its end.
    /// </summary>
    [Collection("Sequential")]
    public class ContinuationCoastTests : IDisposable
    {
        private const string Guid = "aaaaaaaa-0000-0000-0000-00000000000a";
        private readonly List<string> logLines = new List<string>();

        public ContinuationCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        // ---- pure: the coast orbit ----

        [Fact]
        public void ChooseSegment_OrbitEndpoint_KeepsTheLastOrbitSegment()
        {
            Recording rec = Ended("a", 100, 200);
            rec.OrbitSegments.Add(Segment(50, 120, "Kerbin"));
            rec.OrbitSegments.Add(Segment(120, 200, "Mun"));

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: true, out OrbitSegment seg, out bool encode, out string source));
            Assert.Equal("Mun", seg.bodyName);
            Assert.Equal(120.0, seg.startUT);
            Assert.False(encode);
            Assert.Equal("last-orbit-segment", source);
        }

        [Fact]
        public void ChooseSegment_PhysicsEnd_UsesTheTerminalOrbitAndEncodesTheEndAttitude()
        {
            Recording rec = Ended("a", 100, 200);
            rec.OrbitSegments.Add(Segment(50, 120, "Kerbin"));   // an earlier coast, not the end

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out OrbitSegment seg, out bool encode, out string source));
            Assert.Equal("Mun", seg.bodyName);
            Assert.Equal(rec.TerminalOrbitSemiMajorAxis, seg.semiMajorAxis);
            Assert.Equal(rec.TerminalOrbitMeanAnomalyAtEpoch, seg.meanAnomalyAtEpoch);
            Assert.Equal(rec.TerminalOrbitEpoch, seg.epoch);
            Assert.Equal(200.0, seg.startUT);
            Assert.True(encode);
            Assert.Equal("terminal-orbit", source);
        }

        [Theory]
        [InlineData(TerminalState.Landed, "Mun", "terminal-not-orbiting")]
        [InlineData(TerminalState.Destroyed, "Mun", "terminal-not-orbiting")]
        [InlineData(TerminalState.Orbiting, null, "no-terminal-orbit")]
        public void ChooseSegment_NoOrbitToCoastOn_Refuses(TerminalState terminal, string body, string expected)
        {
            Recording rec = Ended("a", 100, 200);
            rec.TerminalStateValue = terminal;
            rec.TerminalOrbitBody = body;

            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out _, out _, out string source));
            Assert.Equal(expected, source);
        }

        // catches: FAR-WATCH-UNFINISHED-END-HOLD-FREEZES, the owner's Minmus and Mun rewatches
        // (2026-12-13): a chain piece with no ending held its ghost and the drone fixed to the
        // ground over its orbit while the vessel's next piece started 1475 s later.
        [Fact]
        public void ChooseSegment_UnfinishedEnd_UsesItsOrbitOnlyWhenAllowed()
        {
            Recording rec = Ended("a", 100, 200);
            rec.TerminalStateValue = null;

            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out _, out _, out string refused));
            Assert.Equal("terminal-not-orbiting", refused);

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out OrbitSegment seg, out _, out string source, allowUnfinished: true));
            Assert.Equal("terminal-orbit", source);
            Assert.Equal("Mun", seg.bodyName);

            rec.TerminalStateValue = TerminalState.Landed;
            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out _, out _, out _, allowUnfinished: true));
        }

        private static TrajectoryPoint MunFrame(double ut, double lat, double lon, double alt, float vx, float vy, float vz)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Mun",
                rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f),
                velocity = new UnityEngine.Vector3(vx, vy, vz),
            };
        }

        // catches: REWATCH-STUCK-ON-SKIPPED-PIECE, the Mun standing still under the watched ship
        // (owner, 2026-12-15). The two last frames of the owner's "Mun 9 - CL2" docked piece
        // 798e505c (60 s, no orbit segment, no terminal orbit); the conic is checked against the
        // last recorded frame of the next piece 58d40871, 14.7 s later.
        [Fact]
        public void ChooseSegment_UnfinishedEndWithNoStoredOrbit_TakesTheConicOfItsLastFrames()
        {
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = name => name != "Mun"
                ? (UnrecordedCoastBridge.BridgeBody?)null
                : new UnrecordedCoastBridge.BridgeBody
                {
                    Rotation = UnrecordedCoastBridgeTests.MunRotation(),
                    InverseRotThresholdAltitude = 60000.0,
                };
            Recording rec = Ended("a", 3402852.6, 3402912.0);
            rec.TerminalStateValue = null;
            rec.TerminalOrbitBody = null;
            rec.OrbitSegments.Clear();
            rec.TrackSections.Clear();
            var section = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 3402861.84, endUT = 3402912.0,
                frames = new List<TrajectoryPoint>
                {
                    MunFrame(3402910.581772842, -0.1937355567636205, -166.80954857763305, 31191.073719571054,
                        179.988083f, -0.247608349f, -489.176117f),
                    MunFrame(3402911.9617728433, -0.19381380702450773, -166.63129473656784, 31197.584694385732,
                        181.498489f, -0.241920322f, -488.6015f),
                },
            };
            rec.TrackSections.Add(section);

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out OrbitSegment seg, out bool encode, out string source, allowUnfinished: true, bodiesForEndConic: bodies));
            Assert.Equal("end-frames", source);
            Assert.True(encode);
            Assert.True(ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(null, true,
                seg.semiMajorAxis, seg.eccentricity, 200000.0, 0.0));

            TrajectoryMath.BoundaryFrame.BodyRotation rot = UnrecordedCoastBridgeTests.MunRotation();
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, rot.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            const double laterUT = 3402926.661772857;
            orbit.GetStateAtUT(laterUT, out Vector3d pos, out _);
            Assert.True(UnrecordedCoastBridge.TryLiftPosition(
                MunFrame(laterUT, -0.19452584846938384, -164.73314129236218, 31267.324402285536, 0f, 0f, 0f), rot,
                (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, rot.Radius), out Vector3d recorded));
            Assert.InRange((pos - recorded).magnitude, 0.0, 50.0);

            // A stored orbit older than a later burn (a docked recording keeps its last segment
            // from before the rendezvous) gives way to the last frames; a stored orbit from after
            // the burn, or with no burn after it, is kept.
            rec.TerminalStateValue = TerminalState.Docked;
            rec.TerminalOrbitBody = "Mun";
            rec.TerminalOrbitSemiMajorAxis = 260000.0;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitEpoch = 3402000.0;
            rec.TrackSections.Insert(0, new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute,
                startUT = 3402855.0, endUT = 3402861.84, frames = new List<TrajectoryPoint>(),
            });
            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out OrbitSegment afterBurn, out _, out source, allowUnfinished: true, bodiesForEndConic: bodies));
            Assert.Equal("end-frames", source);
            Assert.Equal(seg.semiMajorAxis, afterBurn.semiMajorAxis);
            // With no body to lift the frames with, the old orbit is refused, not used.
            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out _, out _, out source, allowUnfinished: true, bodiesForEndConic: name => null));
            Assert.StartsWith("terminal-orbit-before-burn end-frames=", source);
            // Copied from a segment that outlasts the burn: still the end's orbit.
            rec.OrbitSegments.Add(new OrbitSegment { bodyName = "Mun", startUT = 3402862.0, endUT = 3402900.0,
                epoch = 3402000.0, semiMajorAxis = 260000.0, eccentricity = 0.01 });
            Assert.False(ParsekPlaybackPolicy.IsStoredOrbitOlderThanItsEnd(rec));
            rec.OrbitSegments.Clear();
            rec.TerminalOrbitEpoch = 3402912.0;
            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out _, out _, out source, allowUnfinished: true, bodiesForEndConic: bodies));
            Assert.Equal("terminal-orbit", source);
            rec.TrackSections.RemoveAt(0);
            rec.TerminalStateValue = null;
            rec.TerminalOrbitBody = null;

            // An orbiting end, a landed last section and frames that stop short all refuse.
            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out _, out _, out _, bodiesForEndConic: bodies));
            section.environment = SegmentEnvironment.SurfaceStationary;
            rec.TrackSections[0] = section;
            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false,
                out _, out _, out string landed, allowUnfinished: true, bodiesForEndConic: bodies));
            Assert.Equal("no-terminal-orbit end-frames=side-not-in-space", landed);
            section.environment = SegmentEnvironment.ExoBallistic;
            rec.TrackSections[0] = section;
            Assert.False(UnrecordedCoastBridge.TryBuildEndConic(rec.TrackSections, 3402990.0, bodies, out _, out string early));
            Assert.Equal(UnrecordedCoastBridge.DeclineFramesEndEarly, early);
        }

        [Theory]
        // sma, ecc, radius, atmosphereTop, expected
        [InlineData(80774.85, 0.0079, 60000.0, 0.0, true)]       // Minmus 9 - CL at 20 km (the playtest)
        [InlineData(231198.0, 0.001, 200000.0, 0.0, true)]       // Minmus 8 - CL2 at 31 km of the Mun
        [InlineData(60500.0, 0.0, 60000.0, 0.0, false)]          // 500 m over Minmus: not clear
        [InlineData(680000.0, 0.0, 600000.0, 70000.0, true)]     // 80 km over Kerbin
        [InlineData(665000.0, 0.0, 600000.0, 70000.0, false)]    // 65 km: in the atmosphere
        [InlineData(900000.0, 0.4, 600000.0, 70000.0, false)]    // periapsis 540 km radius: suborbital
        [InlineData(900000.0, 1.2, 600000.0, 70000.0, false)]    // signs that do not agree
        [InlineData(-230838.0, 2.0, 200000.0, 0.0, true)]        // a Mun arrival, 30.8 km low point
        [InlineData(-230838.0, 1.5, 200000.0, 0.0, false)]       // the same arrival aimed at the ground
        [InlineData(0.0, 0.0, 600000.0, 70000.0, false)]
        [InlineData(double.NaN, 0.0, 600000.0, 70000.0, false)]
        public void UnfinishedEnd_ClearOrbit_TruthTable(double sma, double ecc, double radius, double top, bool expected)
        {
            Assert.Equal(expected, ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(null, true, sma, ecc, radius, top));
            Assert.False(ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(TerminalState.Landed, true, sma, ecc, radius, top));
            Assert.Equal(expected, ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(TerminalState.Docked, true, sma, ecc, radius, top));
            Assert.False(ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(null, false, sma, ecc, radius, top));
        }

        // ---- pure: one frame of a coast ----

        [Theory]
        // currentUT, takeoverDrawn, intact, candidate, waited, takeoverCompleted, expected
        [InlineData(150.0, false, true, true, float.NaN, false, "Hold")]
        [InlineData(150.0, false, false, true, float.NaN, false, "ReleaseGhostLost")]
        [InlineData(150.0, false, false, false, float.NaN, false, "ReleaseGhostLost")]
        [InlineData(90.0, false, true, true, float.NaN, false, "ReleaseInsideRecording")]
        [InlineData(90.0, false, true, false, float.NaN, false, "ReleaseInsideRecording")]
        [InlineData(100.0, true, true, true, float.NaN, false, "ReleaseInsideRecording")]
        [InlineData(150.0, false, true, false, float.NaN, false, "ReleaseTakeoverLost")]
        [InlineData(210.0, true, true, false, 0f, false, "ReleaseTakeoverLost")]
        [InlineData(210.0, true, true, true, 0f, false, "HandOver")]
        [InlineData(210.0, false, true, true, 1f, false, "Hold")]
        [InlineData(210.0, false, true, true, 30f, false, "ReleaseTakeoverMissed")]
        // Past the later recording's end: missed only when its end already played out.
        [InlineData(400.0, false, true, true, 0f, true, "ReleaseTakeoverMissed")]
        [InlineData(400.0, false, true, true, 0f, false, "Hold")]
        [InlineData(400.0, false, true, true, 29f, false, "Hold")]
        [InlineData(400.0, false, true, true, 30f, false, "ReleaseTakeoverMissed")]
        [InlineData(400.0, true, true, true, 0f, false, "HandOver")]
        [InlineData(400.0, false, true, false, 0f, false, "ReleaseTakeoverLost")]
        public void DecideStep_TruthTable(double currentUT, bool takeoverDrawn, bool intact, bool candidate,
            float waited, bool takeoverCompleted, string expectedName)
        {
            var expected = (ContinuationCoastStep)Enum.Parse(typeof(ContinuationCoastStep), expectedName);
            // Recording ends at 100, the later one runs 200 to 300.
            Assert.Equal(expected, ParsekPlaybackPolicy.DecideContinuationCoastStep(
                currentUT, 100.0, 200.0, 300.0, intact, candidate, takeoverDrawn, waited, 30f, takeoverCompleted));
        }

        // ---- pure: the engine's help for the takeover (todo FAR-WATCH-COAST-TAKEOVER-SKIPPED-BY-WARP) ----

        [Theory]
        [InlineData(199.9, 200.0, false)]
        [InlineData(200.0, 200.0, true)]
        [InlineData(5000.0, 200.0, true)]
        [InlineData(double.NaN, 200.0, false)]
        [InlineData(300.0, double.NaN, false)]
        public void TakeoverDue_FromItsStartOn(double currentUT, double takeoverUT, bool expected)
        {
            Assert.Equal(expected, ParsekPlaybackPolicy.IsCoastTakeoverDue(currentUT, takeoverUT));
        }

        // catches: a held completion that already has a ghost (the hand-over frame's own
        // completion would loop), a loop first-run spawn held, or one held with no coast.
        [Theory]
        [InlineData(true, true, false, false, true)]
        [InlineData(true, true, true, false, false)]
        [InlineData(true, true, false, true, false)]
        [InlineData(true, false, false, false, false)]
        [InlineData(false, true, false, false, false)]
        public void HoldCompletionForCoast_OnlyAGhostlessTakeoverCompletion(bool coastWaits, bool due,
            bool ghostWasActive, bool loopFirstRun, bool expected)
        {
            Assert.Equal(expected, ParsekPlaybackPolicy.ShouldHoldCompletionForCoast(coastWaits, due, ghostWasActive, loopFirstRun));
        }

        // The Steam far watch (2026-12-01): #43 coasts for #45 (60949.4-60969.2), the player
        // ramps to 1000x and the clock jumps from 60959.6 to 60982.9, past #45's whole window
        // before its ghost existed. catches: ReleaseTakeoverMissed and A's end hold; the engine
        // not asked to build the takeover; no hand-over line.
        [Fact]
        public void WatchedCoast_ClockSkipsTheTakeoversWindow_HandsOverAtItsEnd()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            float now = 10f;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => laterDrawn);
            policy.TakeoverCompletionFiredOverrideForTesting = idx => false;
            policy.PlaceTakeoverPastItsEndOverrideForTesting = (idx, t) => calls.Add("place:" + idx);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));

            // Before the takeover's start the engine is not asked for anything.
            Assert.False(engine.IsContinuationCoastTakeover(li, 1000.0));
            Assert.False(engine.IsContinuationCoastTakeover(fi, 1500.0));

            // One frame jumps past the later recording's whole window.
            ut = 1500.0;
            policy.UpdateContinuationCoasts();
            Assert.True(engine.IsContinuationCoastTakeover(li, ut));
            Assert.Single(policy.continuationCoasts);
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:", StringComparison.Ordinal));
            Assert.DoesNotContain(logLines, l => l.Contains("ReleaseTakeoverMissed"));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Continuation coast passed the later recording's end: #" + fi)
                && l.Contains("takeover=#" + li) && l.Contains("completed=False")
                && l.Contains("its ghost is built at its end and takes the vessel over there"));

            // The engine built the later ghost at its end: the watch goes to it.
            now += 1f;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.Contains("transfer:" + li, calls);
            // The takeover goes onto its end orbit at the current UT before the watch moves to it.
            Assert.True(calls.IndexOf("place:" + li) >= 0 && calls.IndexOf("place:" + li) < calls.IndexOf("transfer:" + li));
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.IsContinuationCoastTakeover(li, ut));
            Assert.Contains(logLines, l => l.Contains("Continuation coast hands over at the later recording's end: #" + fi)
                && l.Contains("takeover=#" + li) && l.Contains("takeoverEnd=1102.0") && l.Contains("watched=True"));
            Assert.Contains(logLines, l => l.Contains("Continuation coast HandOver")
                && l.Contains("watch handed to the later recording"));
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:", StringComparison.Ordinal));
        }

        // catches: the old rule (past the end = missed) coming back for a takeover whose end
        // really played out without the coast.
        [Fact]
        public void WatchedCoast_TakeoverEndAlreadyPlayedOut_StillMissed()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => fi, calls, () => false);
            policy.TakeoverCompletionFiredOverrideForTesting = idx => idx == li;
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            ut = 1500.0;
            policy.UpdateContinuationCoasts();
            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverMissed"));
            Assert.Contains(logLines, l => l.Contains("completed=True") && l.Contains("the takeover is missed"));
        }

        // One jump passes both ends: the earlier completion starts the coast and the later
        // recording's ghostless completion arrives in the same delivery. catches: the later
        // completion acted on (spawn, unwatched) before the coast could hand over, so the watch
        // fell to the earlier end hold.
        [Fact]
        public void TakeoverCompletion_DeliveredBeforeTheHandOver_IsTakenBack()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 1500.0;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => fi, calls, () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));

            TrajectoryPlaybackFlags laterFlags = Flags(later);
            laterFlags.needsSpawn = true;
            engine.RunPastEndFrameTailForTesting(li, later, laterFlags, ut, queueCompletion: true);

            Assert.False(engine.IsCompletionFiredForTesting(li));
            Assert.DoesNotContain("spawn", calls);
            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Continuation coast takeover completion held: #" + li)
                && l.Contains("coast=#" + fi) && l.Contains("reopened=True"));
        }

        // catches: the engine hook left unwired (the engine would never build the takeover).
        [Fact]
        public void Policy_WiresTheEnginesCoastTakeoverHook()
        {
            var engine = MakeEngine();
            MakePolicy(engine, () => 0.0, () => 0f, () => -1, new List<string>(), () => false);
            Assert.NotNull(engine.IsContinuationCoastTakeover);
            Assert.False(engine.IsContinuationCoastTakeover(0, 10.0));
        }

        // catches: REWATCH-SWITCH-TO-COASTING-PROBE-FAILS, the owner's Jool rewatch (2026-12-26): ]
        // to a probe that coasts between two of its recordings. It came off a carrier, so at the
        // clock the retire rule of parent-anchored ships took its ghost and the watch was lost.
        [Fact]
        public void WatchOnACoastingSeparatedProbe_LoadsItAtItsEnd_AndDoesNotRetireIt()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.ParentAnchorRecordingId = "carrier";
            first.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100,
                endUT = 200,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100, bodyName = "Mun", altitude = 50000 },
                    new TrajectoryPoint { ut = 200, bodyName = "Mun", altitude = 50000 },
                },
            });
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            var engine = MakeEngine();
            MakePolicy(engine, () => ut, () => 10f, () => -1, new List<string>(), () => false);
            var state = new GhostPlaybackState { vesselName = first.VesselName };
            engine.ghostStates[fi] = state;

            // Not coasting yet: a clock past the end is left as it is.
            Assert.Equal(700.0, engine.ResolveWatchLoadUT(fi, first, 700.0));

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(engine.IsGhostKeptPastEnd(fi));
            Assert.False(engine.IsGhostKeptPastEnd(li));
            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(first, 700.0));
            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(first, first.EndUT));

            Assert.Equal(200.0, engine.ResolveWatchLoadUT(fi, first, 700.0));
            Assert.Equal(150.0, engine.ResolveWatchLoadUT(fi, first, 150.0));
            Assert.Equal(700.0, engine.ResolveWatchLoadUT(li, later, 700.0));

            // The watch entry itself: past the retire rule it builds the ghost, which needs Unity.
            Record.Exception(() => engine.EnsureGhostVisualsLoadedForWatch(fi, first, 700.0, 700.0));
            Assert.False(state.anchorRetiredThisFrame);
            Assert.DoesNotContain(logLines, l => l.Contains("recorded-relative-retired"));
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("Watch loads a ghost that flies on past its end: #" + fi)
                && l.Contains("ut=700.0 loadedAt=200.0"));
        }

        // catches: the engine's past-end completion running before the coast takeover hold, or
        // the warp-hide exemption placed after the warp-hide return.
        [Fact]
        public void Engine_CoastTakeoverHoldsSitBeforeTheirReturns()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostPlaybackEngine.cs"));
            string entry = FarWatchSource.Body(src, "internal void UpdatePlaybackEntry(");
            int exempt = entry.IndexOf("if (suppressGhosts && IsCoastTakeoverSlot(i, ctx.currentUT))", StringComparison.Ordinal);
            int hide = entry.IndexOf("if (suppressGhosts && GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(", StringComparison.Ordinal);
            int hold = entry.IndexOf("HoldPastEndForCoastTakeover(", StringComparison.Ordinal);
            int complete = entry.IndexOf("HandlePastEndGhost(i, traj, f, ctx, state, ghostActive, hasPointData);", StringComparison.Ordinal);
            Assert.True(exempt >= 0 && hide >= 0 && hold >= 0 && complete >= 0, entry);
            Assert.True(exempt < hide, "the exemption precedes the warp-hide return");
            Assert.True(hold < complete, "the takeover hold precedes the past-end completion");
            string held = FarWatchSource.Body(src, "private void HoldPastEndForCoastTakeover(");
            Assert.Contains("endCtx.currentUT = traj.EndUT;", held);
            Assert.Contains("allowEarlyDestroyedDebrisCompletion: false", held);
            Assert.DoesNotContain("QueuePastEndCompletedEvent", held);
        }

        // ---- the policy, driven through the engine's real completion tail ----

        [Fact]
        public void WatchedEnd_LaterRecordingOwnsIt_CoastsThenHandsTheWatchOver()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            float now = 10f;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(engine.HasGhost(fi));
            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:", StringComparison.Ordinal));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Watch hold extended: the watched ghost coasts past its end for the later recording")
                && l.Contains("endUT=200.0") && l.Contains("until=1082.0") && l.Contains("id=later")
                && l.Contains("orbit=terminal-orbit"));

            // The gap: the ghost is drawn on its orbit every frame, the watch untouched.
            for (int k = 0; k < 3; k++)
            {
                ut = 300.0 + k * 200.0;
                now += 1f;
                policy.UpdateContinuationCoasts();
            }
            Assert.Equal(3, calls.FindAll(c => c == "position:first").Count);
            Assert.True(engine.HasGhost(fi));

            // The engine keeps holding the coasting ghost.
            Assert.True(engine.IsGhostHeld(fi));

            // The later recording starts and its ghost is drawn: watch handed over, coast gone.
            ut = 1082.5;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.Contains("transfer:" + li, calls);
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("Continuation coast HandOver")
                && l.Contains("watch handed to the later recording"));
        }

        [Fact]
        public void UnwatchedEnd_LaterRecordingOwnsIt_GhostCoastsUntilTheTakeover()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 5f, () => -1, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("Ghost coasts past its end for the later recording"));

            ut = 1083.0;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.False(engine.HasGhost(fi));
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));
        }

        [Fact]
        public void WatchedCoast_TakeoverNeverDrawn_FallsBackToTheEndHold()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            float now = 10f;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            ut = 1083.0;
            policy.UpdateContinuationCoasts();   // reaches the takeover UT, starts the wait
            now += ParsekPlaybackPolicy.ContinuationCoastTakeoverWaitSeconds + 1f;
            policy.UpdateContinuationCoasts();

            Assert.Contains("hold:" + (now + ParsekPlaybackPolicy.ContinuationCoastFallbackHoldSeconds)
                .ToString("F1", System.Globalization.CultureInfo.InvariantCulture), calls);
            Assert.Empty(policy.continuationCoasts);
            Assert.True(engine.HasGhost(fi));   // the end hold destroys it when it expires
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverMissed")
                && l.Contains("fallback to the end hold"));
        }

        [Fact]
        public void WatchedEnd_NoLaterRecording_HoldsForTheFiveSecondCountdown()
        {
            Recording only = Ended("only", 100, 200);
            RecordingStore.AddRecordingWithTreeForTesting(only);
            int oi = IndexOf(only);

            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => oi, calls, () => false);
            engine.ghostStates[oi] = new GhostPlaybackState { vesselName = only.VesselName };

            engine.RunPastEndFrameTailForTesting(oi, only, Flags(only), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("No continuation coast for #" + oi)
                && l.Contains("watched=True") && l.Contains("end behaviour unchanged"));
            // The end hold is the watch-end countdown: 5 real seconds from now (10), where it
            // was 3 before (todo WATCH-END-COUNTDOWN), and the ghost kept for it.
            Assert.Contains("endhold:15.0", calls);
            Assert.Contains("countdown:ghost-ended", calls);
            Assert.Contains(logLines, l => l.Contains("Watch hold started for #" + oi + ": 5s"));
            Assert.True(engine.HasGhost(oi));
        }

        [Fact]
        public void UnwatchedEnd_NoLaterRecording_GhostDestroyedAtItsEnd()
        {
            Recording only = Ended("only", 100, 200);
            RecordingStore.AddRecordingWithTreeForTesting(only);
            int oi = IndexOf(only);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[oi] = new GhostPlaybackState { vesselName = only.VesselName };

            engine.RunPastEndFrameTailForTesting(oi, only, Flags(only), 201.0, queueCompletion: true);

            Assert.False(engine.HasGhost(oi));
            Assert.Empty(policy.continuationCoasts);
        }

        [Fact]
        public void DestroyedCoastingGhost_DropsItsCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);
            Assert.NotEmpty(policy.continuationCoasts);

            engine.DestroyGhost(fi, first, default(TrajectoryPlaybackFlags), reason: "soft cap");

            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("Continuation coast dropped: ghost destroyed id=first"));
        }

        [Fact]
        public void TakeoverCandidate_OnlyARecordingInEffect_HiddenOrNot()
        {
            Recording rec = Ended("x", 100, 200);
            var effective = new HashSet<string> { "x" };
            Assert.True(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, effective, null));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, new HashSet<string>(), null));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, null, null));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(null, effective, null));
            // The core's timeline-inactive rule applies on top of the ERS membership.
            var retired = new Dictionary<string, TimelineInactiveReason>
            {
                { "x", TimelineInactiveReason.RewindRetired },
            };
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, effective, retired));
            // A flight the player hides still takes the ship over.
            rec.PlaybackEnabled = false;
            Assert.True(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, effective, null));
        }

        // Owner rule 2026-12-30: a ship used later by a saved flight is there as a ghost until that flight takes it.
        // Hiding that flight hides the flight, not the ship that waits for it (the map and CommNet hold it too).
        // catches: the ship gone from its end on, and one still drawn while the hidden flight carries it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TakeoverHiddenByThePlayer_TheShipWaitsForItAndGoesWhenItStarts(bool watched)
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            later.PlaybackEnabled = false;
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => watched ? fi : -1, calls, () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(policy.continuationCoasts.TryGetValue("first", out ContinuationCoast coast));
            Assert.Equal(1082.0, coast.TakeoverUT);
            ut = 1081.0;
            policy.UpdateContinuationCoasts();
            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            Assert.True(engine.HasGhost(fi));

            // No wait for a ghost that never comes: the hidden flight carries the ship from here on.
            ut = 1082.0;
            policy.UpdateContinuationCoasts();
            Assert.Empty(policy.continuationCoasts);
            Assert.Equal(watched, engine.HasGhost(fi));   // a watch keeps it for its end hold
            Assert.Equal(watched, calls.Exists(c => c.StartsWith("hold:", StringComparison.Ordinal)));
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverHidden") && l.Contains("id=first"));
        }

        // The engine builds a takeover's ghost at its end and holds its completion for the hand-over. A hidden one
        // has no ghost. catches: its completion (and the ship it brings) taken back for a ghost that never comes.
        [Fact]
        public void HiddenTakeover_CompletionIsNotHeldForTheHandOver()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            later.PlaybackEnabled = false;
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(policy.continuationCoasts.ContainsKey("first"));

            Assert.False(engine.IsContinuationCoastTakeover(li, 1090.0));
            later.PlaybackEnabled = true;
            Assert.True(engine.IsContinuationCoastTakeover(li, 1090.0));
        }

        [Fact]
        public void UnwatchedEnd_TakeoverRetiredByARewind_NoCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var scenario = new ParsekScenario();
            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "later" });
            ParsekScenario.SetInstanceForTesting(scenario);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for") && l.Contains("id=first"));
        }

        // A hidden flight between two drawn ones. catches: the ship gone from the start of the hidden flight until the
        // next drawn one (a hidden slot can draw no wait of its own), also when the hidden flight follows at once.
        [Theory]
        [InlineData(500.0, TerminalState.Orbiting, true)]
        [InlineData(200.0, TerminalState.Orbiting, true)]
        // It ends inside another ship, which may be drawn with this one in it: no second copy beside that.
        [InlineData(500.0, TerminalState.Docked, false)]
        public void HiddenFlightBetweenTwoDrawnOnes_TheShipWaitsForTheDrawnOne(
            double hiddenStart, TerminalState hiddenEnd, bool looksPast)
        {
            Recording first = Ended("first", 100, 200);
            Recording hidden = Ended("hidden", hiddenStart, 520);
            hidden.PlaybackEnabled = false;
            hidden.TerminalStateValue = hiddenEnd;
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = "hidden";
            hidden.TerminalSpawnSupersededByRecordingId = "later";
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(hidden);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), hi = IndexOf(hidden);

            double ut = 201.0;
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(policy.continuationCoasts.TryGetValue("first", out ContinuationCoast coast));
            Assert.Equal(looksPast ? "later" : "hidden", coast.TakeoverRecordingId);
            Assert.Equal(looksPast ? 1082.0 : 500.0, coast.TakeoverUT);
            ut = 501.0;
            policy.UpdateContinuationCoasts();
            ut = 521.0;
            TrajectoryPlaybackFlags f = Flags(hidden);
            f.skipGhost = true;
            f.skipReason = GhostPlaybackSkipReason.PlaybackDisabled;
            engine.RunPastEndFrameTailForTesting(hi, hidden, f, ut, queueCompletion: true);
            ut = 800.0;
            policy.UpdateContinuationCoasts();
            Assert.Equal(looksPast, engine.HasGhost(fi));
            Assert.False(engine.HasGhost(hi));
        }

        private ParsekPlaybackPolicy StartWaitBeforeAMiddleFlight(bool middleHidden, Func<double> ut,
            out GhostPlaybackEngine engine, out Recording middle, out int fi, out int mi, Action<Recording> change = null)
        {
            Recording first = Ended("first", 100, 200);
            middle = Ended("middle", 500, 520);
            middle.PlaybackEnabled = !middleHidden;
            change?.Invoke(middle);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = "middle";
            middle.TerminalSpawnSupersededByRecordingId = "later";
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(middle);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            fi = IndexOf(first);
            mi = IndexOf(middle);
            engine = MakeEngine();
            var policy = MakePolicy(engine, ut, () => 10f, () => -1, new List<string>(), () => false);
            policy.IsGhostDrawnOverrideForTesting = null;
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut(), queueCompletion: true);
            return policy;
        }

        // catches: the ship drawn twice, once waiting for the later flight and once flying the middle one.
        [Theory]
        [InlineData(300.0)]
        [InlineData(505.0)]
        public void MiddleFlightShownAgainDuringTheWait_TakesTheShipOver(double shownAtUT)
        {
            double ut = 201.0;
            var policy = StartWaitBeforeAMiddleFlight(true, () => ut, out var engine, out Recording middle, out int fi, out int mi);
            Assert.Equal("later", policy.continuationCoasts["first"].TakeoverRecordingId);

            ut = shownAtUT;
            middle.PlaybackEnabled = true;
            policy.UpdateContinuationCoasts();
            Assert.Equal("middle", policy.continuationCoasts["first"].TakeoverRecordingId);
            Assert.True(engine.HasGhost(fi));

            ut = 506.0;
            engine.ghostStates[mi] = new GhostPlaybackState { vesselName = middle.VesselName };
            policy.UpdateContinuationCoasts();
            Assert.False(engine.HasGhost(fi));
            Assert.True(engine.HasGhost(mi));
        }

        [Fact]
        public void MiddleFlightShownAgainAfterItsTime_TheWaitGoesOn()
        {
            double ut = 201.0;
            var policy = StartWaitBeforeAMiddleFlight(true, () => ut, out var engine, out Recording middle, out int fi, out _);
            ut = 600.0;
            middle.PlaybackEnabled = true;
            policy.UpdateContinuationCoasts();
            Assert.Equal("later", policy.continuationCoasts["first"].TakeoverRecordingId);
            Assert.True(engine.HasGhost(fi));
        }

        [Fact]
        public void MiddleFlightHiddenDuringTheWait_TheShipWaitsForTheNextDrawnOne()
        {
            double ut = 201.0;
            var policy = StartWaitBeforeAMiddleFlight(false, () => ut, out var engine, out Recording middle, out int fi, out _);
            Assert.Equal("middle", policy.continuationCoasts["first"].TakeoverRecordingId);
            ut = 300.0;
            middle.PlaybackEnabled = false;
            policy.UpdateContinuationCoasts();
            ut = 800.0;
            policy.UpdateContinuationCoasts();
            Assert.Equal("later", policy.continuationCoasts["first"].TakeoverRecordingId);
            Assert.True(engine.HasGhost(fi));
        }

        // The hidden flight is another ship's, which took this one in: its next piece may be drawn with this one in it.
        [Fact]
        public void HiddenFlightOfAnotherShipThatTookItIn_IsNotLookedPast()
        {
            double ut = 201.0;
            var policy = StartWaitBeforeAMiddleFlight(true, () => ut, out _, out _, out _, out _, m =>
            {
                m.VesselPersistentId = 987654u;
                m.RecordedVesselGuid = "bbbbbbbb-0000-0000-0000-00000000000b";
            });
            Assert.Equal("middle", policy.continuationCoasts["first"].TakeoverRecordingId);
        }

        // catches: an unwatched coast missing its takeover (and destroying its ghost through the
        // missed-takeover release) because the later recording's ghost is beyond the render
        // range, where the distance tier keeps its state but unloads its visuals.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void Takeover_StateWithoutVisuals_HandsAnUnwatchedCoastOverButNotAWatchedOne(
            bool watched, bool expectHandOver)
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => watched ? fi : -1, calls, () => false);
            policy.IsGhostDrawnOverrideForTesting = null;
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(policy.continuationCoasts.ContainsKey("first"));

            // The later recording plays, its visuals unloaded by the distance tier.
            engine.ghostStates[li] = new GhostPlaybackState { vesselName = later.VesselName };
            ut = 1082.5;
            policy.UpdateContinuationCoasts();

            Assert.Equal(!expectHandOver, policy.continuationCoasts.ContainsKey("first"));
            Assert.Equal(expectHandOver, logLines.Exists(l => l.Contains("Continuation coast HandOver")));
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));
        }

        // catches: a coasting ghost whose visuals the distance tier unloaded before its end
        // warning `could not be placed on its orbit` (a WRN line) instead of drawing nothing.
        [Fact]
        public void CoastWithUnloadedVisuals_DrawsNothingAndDoesNotWarn()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 10f, () => -1, calls, () => false);
            policy.PositionContinuationCoastOverrideForTesting = null;
            policy.CoastDistanceOverrideForTesting = (coast, at) => double.NaN;
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            for (int k = 0; k < 3; k++)
            {
                ut = 300.0 + k * 100.0;
                policy.UpdateContinuationCoasts();
            }

            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            Assert.Single(logLines.FindAll(l => l.Contains("Coasting ghost has no loaded visuals (distance tier)")
                && l.Contains("id=first")));
            Assert.DoesNotContain(logLines, l => l.Contains("could not be placed on its orbit"));
        }

        // ---- the takeover candidate is re-checked every frame ----

        /// <summary>A coast in its gap at UT 300; <paramref name="watchedIndex"/> -1 for unwatched.</summary>
        private ParsekPlaybackPolicy StartCoast(bool watched, List<string> calls, Func<double> ut,
            out GhostPlaybackEngine engine, out Recording first, out Recording later, out int fi)
        {
            first = Ended("first", 100, 200);
            later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int index = IndexOf(first);
            fi = index;
            engine = MakeEngine();
            var policy = MakePolicy(engine, ut, () => 10f, () => watched ? index : -1, calls, () => false);
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(index, first, Flags(first), 201.0, queueCompletion: true);
            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            policy.UpdateContinuationCoasts();
            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            return policy;
        }

        [Fact]
        public void WatchedCoast_TakeoverHiddenMidGap_KeepsWaiting()
        {
            double ut = 300.0;
            var calls = new List<string>();
            var policy = StartCoast(true, calls, () => ut, out var engine, out _, out Recording later, out int fi);

            later.PlaybackEnabled = false;
            ut = 500.0;
            policy.UpdateContinuationCoasts();

            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            Assert.True(engine.HasGhost(fi));
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:", StringComparison.Ordinal));
        }

        [Fact]
        public void UnwatchedCoast_TakeoverSupersededMidGap_DestroysTheGhost()
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            double ut = 300.0;
            var calls = new List<string>();
            var policy = StartCoast(false, calls, () => ut, out var engine, out _, out _, out int fi);

            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr_test",
                OldRecordingId = "later",
                NewRecordingId = "elsewhere",
            });
            scenario.SupersedeStateVersion++;
            ut = 500.0;
            policy.UpdateContinuationCoasts();

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverLost") && l.Contains("id=first"));
        }

        [Fact]
        public void UnwatchedCoast_TakeoverRemovedFromTheCommittedList_DestroysTheGhost()
        {
            double ut = 300.0;
            var calls = new List<string>();
            var policy = StartCoast(false, calls, () => ut, out var engine, out _, out Recording later, out int fi);

            RecordingStore.RemoveCommittedAt(IndexOf(later), null);
            ut = 500.0;
            policy.UpdateContinuationCoasts();

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverLost") && l.Contains("takeover=#-1"));
        }

        [Fact]
        public void UnwatchedCoast_TakeoverSuppressedByAReFlySession_DestroysTheGhost()
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            double ut = 300.0;
            var calls = new List<string>();
            var policy = StartCoast(false, calls, () => ut, out var engine, out _, out _, out int fi);

            scenario.ActiveReFlySessionMarker = new ReFlySessionMarker
            {
                SessionId = "sess_test",
                OriginChildRecordingId = "later",
                ActiveReFlyRecordingId = "later",
            };
            Assert.DoesNotContain(EffectiveState.ComputeERS(), r => r.RecordingId == "later");
            ut = 500.0;
            policy.UpdateContinuationCoasts();

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
        }

        [Fact]
        public void TakeoverNotCommitted_NoCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            later.MergeState = MergeState.NotCommitted;
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
        }

        // ---- the warp mesh hide ----

        [Fact]
        public void UnwatchedCoast_FollowsTheEnginesWarpHide_AndShowsAgainBelowTheHideRate()
        {
            double ut = 300.0;
            var calls = new List<string>();
            var policy = StartCoast(false, calls, () => ut, out var engine, out _, out _, out int fi);
            Assert.Contains("visible:first=True", calls);

            calls.Clear();
            engine.lastFrameWarpRate = 1000f;
            ut = 400.0;
            policy.UpdateContinuationCoasts();
            Assert.Contains("visible:first=False", calls);

            calls.Clear();
            engine.lastFrameWarpRate = 5f;
            ut = 500.0;
            policy.UpdateContinuationCoasts();
            Assert.Contains("visible:first=True", calls);

            // The map view keeps ghosts placed and drawn at any rate.
            calls.Clear();
            engine.lastFrameWarpRate = 1000f;
            engine.lastFrameMapViewEnabled = true;
            policy.UpdateContinuationCoasts();
            Assert.Contains("visible:first=True", calls);
        }

        [Fact]
        public void WarpHideQuery_IsTheEnginesRule()
        {
            Recording rec = Ended("x", 100, 200);
            var engine = MakeEngine();
            engine.lastFrameWarpRate = 1000f;
            Assert.True(engine.IsWarpHidingGhostMesh(0, rec, 300.0));
            engine.lastFrameProtectedIndex = 0;   // a watch on it exempts it
            Assert.False(engine.IsWarpHidingGhostMesh(0, rec, 300.0));
            Assert.True(engine.IsWarpHidingGhostMesh(1, rec, 300.0));
            engine.lastFrameProtectedIndex = -1;
            engine.lastFrameWarpRate = 1f;
            Assert.False(engine.IsWarpHidingGhostMesh(0, rec, 300.0));
        }

        // ---- the loop guards ----

        [Fact]
        public void LoopFirstRunCompletion_NeverCoasts()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            var state = new GhostPlaybackState { vesselName = first.VesselName };
            engine.ghostStates[fi] = state;

            var evt = new PlaybackCompletedEvent
            {
                Index = fi, Trajectory = first, State = state, Flags = Flags(first),
                CurrentUT = 201.0, LoopFirstRun = true, GhostWasActive = true,
            };
            Assert.False(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.Empty(policy.continuationCoasts);

            evt.LoopFirstRun = false;
            Assert.True(policy.TryStartContinuationCoast(evt, watched: false));
        }

        [Fact]
        public void LoopUnitMemberCompletion_NeverCoasts()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            var state = new GhostPlaybackState { vesselName = first.VesselName };
            engine.ghostStates[fi] = state;
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: fi, memberIndices: new[] { fi },
                spanStartUT: 100, spanEndUT: 200, cadenceSeconds: 150, phaseAnchorUT: 100);
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { fi, unit } },
                new Dictionary<int, int> { { fi, fi } }));

            var evt = new PlaybackCompletedEvent
            {
                Index = fi, Trajectory = first, State = state, Flags = Flags(first), CurrentUT = 201.0,
            };
            Assert.False(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.Empty(policy.continuationCoasts);
        }

        // ---- debris a later flight takes over (todo DEBRIS-GONE-UNTIL-ITS-DOCK) ----

        /// <summary>A depot half with no command part: its recording ended, and the joined ship of a later
        /// dock, another launch, starts at 1082 and carries it on.</summary>
        private static Recording[] DebrisThenDock(TerminalState end, bool marked, out PlaybackCompletedEvent evt,
            bool ghostWasActive = true)
        {
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            Recording debris = Ended("half", 100, 160);
            debris.IsDebris = true;
            debris.TerminalStateValue = end;
            Recording joined = Ended("joined", 1082, 1102);
            joined.VesselPersistentId = 999;
            joined.RecordedVesselGuid = "11112222333344445555666677778888";
            if (marked)
                debris.TerminalSpawnSupersededByRecordingId = joined.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(debris);
            RecordingStore.AddRecordingWithTreeForTesting(joined);
            evt = new PlaybackCompletedEvent
            {
                Index = IndexOf(debris), Trajectory = debris, Flags = Flags(debris),
                CurrentUT = 161.0, GhostWasActive = ghostWasActive,
            };
            return new[] { debris, joined };
        }

        // catches: the end spawn of the debris refused (the dock's mark) while its wait was refused too,
        // so the ship was gone from its recording's end to the dock.
        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void DebrisALaterFlightDocksWith_WaitsUntilTheDock(TerminalState end)
        {
            Recording[] recs = DebrisThenDock(end, marked: true, out PlaybackCompletedEvent evt);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 161.0, () => 10f, () => -1, new List<string>(), () => false);
            evt.State = engine.ghostStates[evt.Index] = new GhostPlaybackState { vesselName = "half" };

            Assert.True(policy.TryStartContinuationCoast(evt, watched: false));

            var coast = policy.continuationCoasts[recs[0].RecordingId];
            Assert.Equal(1082.0, coast.TakeoverUT);
            Assert.Equal(recs[1].RecordingId, coast.TakeoverRecordingId);
            Assert.Equal(end != TerminalState.Orbiting, coast.Stands);
        }

        // The other way the end spawn is withheld: the ghost chain claims the debris for the dock.
        [Fact]
        public void DebrisAGhostChainClaims_WaitsUntilTheDock()
        {
            Recording[] recs = DebrisThenDock(TerminalState.Orbiting, marked: false, out PlaybackCompletedEvent evt);
            recs[1].ParentBranchPointId = "dock";
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 161.0, () => 10f, () => -1, new List<string>(), () => false);
            evt.State = engine.ghostStates[evt.Index] = new GhostPlaybackState { vesselName = "half" };
            var chain = new GhostChain
            {
                OriginalVesselPid = 4242, SpawnUT = 1102, TipRecordingId = "joined", Links = new List<ChainLink>(),
            };
            chain.Links.Add(new ChainLink
            {
                recordingId = "docker", branchPointId = "dock", ut = 1082, interactionType = "MERGE",
                claimedVesselPid = 4242, recordedVesselGuid = Guid,
            });
            policy.host.activeGhostChains = new Dictionary<uint, GhostChain> { { 4242, chain } };
            evt.Flags.endSpawnLeftToGhostChain = true;

            Assert.True(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.Equal(1082.0, policy.continuationCoasts["half"].TakeoverUT);
        }

        // A scene entered during the wait: a ghost with no model is kept for it, and no map vessel is asked
        // for (owner: debris has no map icon and no Tracking Station row).
        [Fact]
        public void DebrisWaitEnteredLate_KeepsAGhost_AndAsksForNoMapVessel()
        {
            DebrisThenDock(TerminalState.Orbiting, marked: true, out PlaybackCompletedEvent evt, ghostWasActive: false);
            evt.CurrentUT = 500.0;
            GhostMapPresence.ResetForTesting();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 500.0, () => 10f, () => -1, new List<string>(), () => false);

            Assert.True(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.True(engine.HasGhost(evt.Index));
            Assert.False(GhostMapPresence.flightPendingMapVessels.ContainsKey(evt.Index));
        }

        // Nobody takes it over: nothing waits, its end spawn brings the real vessel as before.
        [Fact]
        public void DebrisNobodyTakesOver_DoesNotWait()
        {
            DebrisThenDock(TerminalState.Orbiting, marked: false, out PlaybackCompletedEvent evt);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 161.0, () => 10f, () => -1, new List<string>(), () => false);
            evt.State = engine.ghostStates[evt.Index] = new GhostPlaybackState { vesselName = "half" };

            Assert.False(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.Empty(policy.continuationCoasts);
        }

        // Debris is no loop member: it rides the clock of the recording it came off.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DebrisRidingALoopedShip_DoesNotWait(bool missionLoop)
        {
            Recording[] recs = DebrisThenDock(TerminalState.Orbiting, marked: true, out PlaybackCompletedEvent evt);
            Recording ship = Ended("ship", 0, 200);
            ship.VesselPersistentId = 77;
            RecordingStore.AddRecordingWithTreeForTesting(ship);
            int si = IndexOf(ship);
            recs[0].LoopSyncParentIdx = si;
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 161.0, () => 10f, () => -1, new List<string>(), () => false);
            evt.State = engine.ghostStates[evt.Index] = new GhostPlaybackState { vesselName = "half" };
            if (missionLoop)
                engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { si, new GhostPlaybackLogic.LoopUnit(
                        ownerIndex: si, memberIndices: new[] { si },
                        spanStartUT: 0, spanEndUT: 200, cadenceSeconds: 250, phaseAnchorUT: 0) } },
                    new Dictionary<int, int> { { si, si } }));
            else
                ship.LoopPlayback = true;

            Assert.False(policy.TryStartContinuationCoast(evt, watched: false));
        }

        // ---- fixtures ----

        private static Recording Ended(string id, double start, double end)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "P1",
                VesselPersistentId = 4242,
                RecordedVesselGuid = Guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Mun",
                TerminalOrbitInclination = 3.0,
                TerminalOrbitEccentricity = 0.01,
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitLAN = 10.0,
                TerminalOrbitArgumentOfPeriapsis = 20.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.5,
                TerminalOrbitEpoch = end,
            };
        }

        private static OrbitSegment Segment(double start, double end, string body)
        {
            return new OrbitSegment
            {
                startUT = start,
                endUT = end,
                bodyName = body,
                semiMajorAxis = 700000.0,
                eccentricity = 0.01,
                epoch = start,
            };
        }

        private static TrajectoryPlaybackFlags Flags(Recording rec)
        {
            return new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId,
                needsSpawn = false,
                chainEndUT = rec.EndUT,
            };
        }

        private static GhostPlaybackEngine MakeEngine()
        {
            return new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
        }

        private static ParsekPlaybackPolicy MakePolicy(GhostPlaybackEngine engine, Func<double> ut,
            Func<float> now, Func<int> watched, List<string> calls, Func<bool> laterDrawn)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            return new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                WarpRateOverrideForTesting = () => 1f,
                StartEndWatchHoldOverrideForTesting = (until, pending, max) => calls.Add(
                    "endhold:" + until.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) => calls.Add("countdown:" + reason),
                ApplyContinuationCoastVisibilityOverrideForTesting = (coast, visible) => calls.Add(
                    "visible:" + coast.RecordingId + "=" + visible),
                CurrentUTOverrideForTesting = ut,
                CurrentRealTimeOverrideForTesting = now,
                WatchedRecordingIndexOverrideForTesting = watched,
                ExitWatchModeOverrideForTesting = () => calls.Add("exit-watch"),
                SpawnVesselOrChainTipOverrideForTesting = (r, i) => calls.Add("spawn"),
                PositionContinuationCoastOverrideForTesting = (coast, t) =>
                {
                    calls.Add("position:" + coast.RecordingId);
                    return true;
                },
                TransferWatchOverrideForTesting = idx =>
                {
                    calls.Add("transfer:" + idx);
                    return true;
                },
                StartWatchHoldOverrideForTesting = until => calls.Add(
                    "hold:" + until.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                IsGhostDrawnOverrideForTesting = idx => laterDrawn(),
                FindNextWatchTargetOverrideForTesting = (idx, rec) => -1,
            };
        }

        private static int IndexOf(Recording rec)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int k = 0; k < committed.Count; k++)
                if (ReferenceEquals(committed[k], rec)) return k;
            return -1;
        }
    }
}
