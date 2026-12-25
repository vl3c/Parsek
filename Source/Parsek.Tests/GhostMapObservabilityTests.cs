using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure-static tests for the observability widening in
    /// <see cref="GhostMapPresence"/> (PR #547 follow-up). These tests cover the
    /// structured GhostMap decision-line builder and the lifecycle-summary
    /// helper without touching KSP-runtime APIs (FlightGlobals, body lookups,
    /// Vessel.Load). The KSP-dependent create/update/destroy paths are pinned
    /// indirectly: the builder is the single sink every production path calls
    /// through, so its field-population contract is the test surface.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapObservabilityTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostMapObservabilityTests()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // -----------------------------------------------------------------
        // Builder field contract — every documented slot appears when set,
        // and is omitted when unset.
        // -----------------------------------------------------------------

        [Fact]
        public void Builder_AlwaysIncludesActionRecIdxVesselSourceBranchBodyScene()
        {
            var f = GhostMapPresence.NewDecisionFields("create-state-vector-done");
            f.RecordingId = "rec-abc";
            f.RecordingIndex = 7;
            f.VesselName = "Kerbal X";
            f.Source = "StateVector";
            f.Branch = "Relative";
            f.Body = "Kerbin";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("create-state-vector-done", line);
            Assert.Contains("rec=rec-abc", line);
            Assert.Contains("idx=7", line);
            Assert.Contains("vessel=\"Kerbal X\"", line);
            Assert.Contains("source=StateVector", line);
            Assert.Contains("branch=Relative", line);
            Assert.Contains("body=Kerbin", line);
            Assert.Contains("scene=", line);
        }

        [Fact]
        public void Builder_OmitsTerminalFieldsWhenSourceIsNotTerminalOrbit()
        {
            var f = GhostMapPresence.NewDecisionFields("update-state-vector");
            f.RecordingId = "rec-1";
            f.Source = "StateVector";
            f.Branch = "Absolute";
            f.Body = "Kerbin";
            f.StateVecAlt = 1500.0;
            f.StateVecSpeed = 60.0;

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("stateVecAlt=1500", line);
            Assert.Contains("stateVecSpeed=60", line);
            Assert.DoesNotContain("terminalSma", line);
            Assert.DoesNotContain("terminalEcc", line);
            Assert.DoesNotContain("terminalOrbitBody", line);
            Assert.DoesNotContain("anchorPid", line);
        }

        [Fact]
        public void Builder_PopulatesSegmentBlockWhenSegmentSet()
        {
            var seg = new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 500.0,
                semiMajorAxis = 4_070_696,
                eccentricity = 0.84,
                inclination = 0.10,
                meanAnomalyAtEpoch = 1.18,
                epoch = 100.0,
            };
            var f = GhostMapPresence.NewDecisionFields("create-segment-done");
            f.RecordingId = "rec-2";
            f.Source = "Segment";
            f.Branch = "(n/a)";
            f.Body = "Kerbin";
            f.Segment = seg;

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("segmentBody=Kerbin", line);
            Assert.Contains("segmentUT=100.0-500.0", line);
            Assert.Contains("sma=4070696", line);
            Assert.Contains("ecc=0.8400", line);
            Assert.Contains("inc=0.1000", line);
            Assert.Contains("mna=1.1800", line);
            Assert.Contains("epoch=100.0", line);
        }

        [Fact]
        public void Builder_PopulatesAnchorBlockWhenRelativeBranch()
        {
            var f = GhostMapPresence.NewDecisionFields("update-state-vector");
            f.RecordingId = "rec-3";
            f.Source = "StateVector";
            f.Branch = "Relative";
            f.Body = "Kerbin";
            f.AnchorPid = 42u;
            f.AnchorPos = new Vector3d(600000, 50, 600000);
            f.LocalOffset = new Vector3d(5, 7, 11);
            f.WorldPos = new Vector3d(600005, 57, 600011);

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("anchorPid=42", line);
            Assert.Contains("anchorPos=(600000.0,50.0,600000.0)", line);
            Assert.Contains("localOffset=(5.0,7.0,11.0)", line);
            Assert.Contains("worldPos=(600005.0,57.0,600011.0)", line);
        }

        [Fact]
        public void Builder_PopulatesTerminalBlockWhenSourceIsTerminalOrbit()
        {
            var f = GhostMapPresence.NewDecisionFields("create-terminal-orbit-done");
            f.RecordingId = "rec-4";
            f.Source = "TerminalOrbit";
            f.Branch = "(n/a)";
            f.Body = "Kerbin";
            f.TerminalBody = "Kerbin";
            f.TerminalSma = 700000.0;
            f.TerminalEcc = 0.0123;

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("terminalOrbitBody=Kerbin", line);
            Assert.Contains("terminalSma=700000", line);
            Assert.Contains("terminalEcc=0.0123", line);
        }

        [Fact]
        public void Builder_OmitsNanNumericFieldsByDefault()
        {
            var f = GhostMapPresence.NewDecisionFields("create-state-vector-intent");
            f.RecordingId = "rec-5";
            f.Source = "StateVector";
            f.Branch = "(n/a)";
            f.Body = "Kerbin";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.DoesNotContain("terminalSma=", line);
            Assert.DoesNotContain("terminalEcc=", line);
            Assert.DoesNotContain("stateVecAlt=", line);
            Assert.DoesNotContain("stateVecSpeed=", line);
            Assert.DoesNotContain("ut=", line);
        }

        [Fact]
        public void Builder_NullVesselNameRendersAsExplicitPlaceholder()
        {
            var f = GhostMapPresence.NewDecisionFields("destroy");
            f.RecordingId = "rec-6";
            f.RecordingIndex = 9;
            f.VesselName = null;
            f.Source = "StateVector";
            f.Branch = "Absolute";
            f.Body = "Kerbin";
            f.Reason = "session-ended";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("vessel=\"(null)\"", line);
            Assert.Contains("reason=session-ended", line);
        }

        // -----------------------------------------------------------------
        // MapResolutionBranch — translates lowercase resolver tags into the
        // capitalised branch names used by the structured log.
        // -----------------------------------------------------------------

        [Fact]
        public void MapResolutionBranch_TranslatesAllKnownTags()
        {
            Assert.Equal("Absolute", GhostMapPresence.MapResolutionBranch("absolute"));
            Assert.Equal("Relative", GhostMapPresence.MapResolutionBranch("relative"));
            Assert.Equal("BodyFixedPrimary", GhostMapPresence.MapResolutionBranch("body-fixed-primary"));
            Assert.Equal("OrbitalCheckpoint", GhostMapPresence.MapResolutionBranch("orbital-checkpoint"));
            Assert.Equal("no-section", GhostMapPresence.MapResolutionBranch("no-section"));
            Assert.Equal("(n/a)", GhostMapPresence.MapResolutionBranch(null));
        }

        // -----------------------------------------------------------------
        // World-position contract — Absolute uses surfaceLookup, Relative uses
        // the canonical anchor + ResolveRelativePlaybackPosition. Same data,
        // different branch ⇒ different world position. Pin both via the pure
        // helper so the structured-line consumer can reason about the trace.
        // -----------------------------------------------------------------

        [Fact]
        public void WorldPos_AbsoluteBranch_EqualsSurfaceLookupResult()
        {
            var sentinel = new Vector3d(123.0, 456.0, 789.0);
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0,
                endUT = 200,
            };
            var point = new TrajectoryPoint
            {
                ut = 100,
                latitude = -0.0972,
                longitude = -74.5575,
                altitude = 67.0,
                bodyName = "Kerbin",
            };

            var result = GhostMapPresence.ResolveStateVectorWorldPositionPure(
                point,
                section,
                recordingFormatVersion: 6,
                absoluteSurfaceLookup: (lat, lon, alt) => sentinel,
                anchorFound: false,
                anchorWorldPos: default(Vector3d),
                anchorWorldRot: Quaternion.identity,
                anchorVesselId: 0u);

            Assert.True(result.Resolved);
            Assert.Equal("absolute", result.Branch);
            Assert.Equal(sentinel.x, result.WorldPos.x, 6);
            Assert.Equal(sentinel.y, result.WorldPos.y, 6);
            Assert.Equal(sentinel.z, result.WorldPos.z, 6);
        }

        [Fact]
        public void WorldPos_RelativeBranch_EqualsAnchorPosPlusOffset()
        {
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 0,
                endUT = 200,
                anchorVesselId = 42u,
            };
            var point = new TrajectoryPoint
            {
                ut = 100,
                latitude = 5.0,
                longitude = 7.0,
                altitude = 11.0,
                bodyName = "Kerbin",
            };
            var anchorPos = new Vector3d(600000, 50, 600000);
            var surfaceSentinel = new Vector3d(99, 99, 99);

            var result = GhostMapPresence.ResolveStateVectorWorldPositionPure(
                point,
                section,
                recordingFormatVersion: 6,
                absoluteSurfaceLookup: (lat, lon, alt) => surfaceSentinel,
                anchorFound: true,
                anchorWorldPos: anchorPos,
                anchorWorldRot: Quaternion.identity,
                anchorVesselId: 42u);

            Assert.True(result.Resolved);
            Assert.Equal("relative", result.Branch);
            Assert.Equal(42u, result.AnchorPid);
            Assert.Equal(anchorPos.x + 5.0, result.WorldPos.x, 4);
            Assert.Equal(anchorPos.y + 7.0, result.WorldPos.y, 4);
            Assert.Equal(anchorPos.z + 11.0, result.WorldPos.z, 4);
            // Critically NOT the surface lookup sentinel — the bug-class guard.
            Assert.NotEqual(surfaceSentinel.x, result.WorldPos.x);
        }

        // -----------------------------------------------------------------
        // Lifecycle-summary helper — emits the canonical summary line and
        // resets the per-tick counters.
        // -----------------------------------------------------------------

        [Fact]
        public void EmitLifecycleSummary_LogsCountersAndResets()
        {
            // Bump counters via static field reflection-free assignment.
            // These are internal because the production paths increment them.
            GhostMapPresence.lifecycleCreatedThisTick = 3;
            GhostMapPresence.lifecycleDestroyedThisTick = 1;
            GhostMapPresence.lifecycleUpdatedThisTick = 7;

            GhostMapPresence.EmitLifecycleSummary("test-scope", currentUT: 12345.6);

            // VerboseRateLimited dedupes with a 5s window; the very first call for
            // a key always emits, so this should appear in the sink.
            Assert.Contains(logLines, l =>
                l.Contains("[GhostMap]")
                && l.Contains("lifecycle-summary")
                && l.Contains("scope=test-scope")
                && l.Contains("created=3")
                && l.Contains("destroyed=1")
                && l.Contains("updated=7")
                && l.Contains("currentUT=12345.6")
                && l.Contains("mapVisibility[")
                && l.Contains("mapObjMissing=0")
                && l.Contains("orbitRendererMissing=0")
                && l.Contains("iconSuppressed=0"));

            Assert.Equal(0, GhostMapPresence.lifecycleCreatedThisTick);
            Assert.Equal(0, GhostMapPresence.lifecycleDestroyedThisTick);
            Assert.Equal(0, GhostMapPresence.lifecycleUpdatedThisTick);
        }

        [Fact]
        public void BuildLifecycleSummaryMessage_IncludesMapVisibilityCounters()
        {
            var visibility = new GhostMapPresence.GhostMapVisibilityCounters
            {
                uniqueTracked = 5,
                recordingTracked = 3,
                chainTracked = 2,
                mapObjectMissing = 1,
                orbitRendererMissing = 2,
                orbitRendererDisabled = 3,
                drawIconsNone = 4,
                iconSuppressed = 5
            };

            string line = GhostMapPresence.BuildLifecycleSummaryMessage(
                "tracking-station",
                visibility,
                created: 6,
                destroyed: 7,
                updated: 8,
                currentUT: 123.4,
                scene: "SPACECENTER");

            Assert.Contains("scope=tracking-station", line);
            Assert.Contains("vesselsTracked=5", line);
            Assert.Contains("recordingTracked=3", line);
            Assert.Contains("chainTracked=2", line);
            Assert.Contains("created=6", line);
            Assert.Contains("destroyed=7", line);
            Assert.Contains("updated=8", line);
            Assert.Contains("currentUT=123.4", line);
            Assert.Contains("scene=SPACECENTER", line);
            Assert.Contains("mapObjMissing=1", line);
            Assert.Contains("orbitRendererMissing=2", line);
            Assert.Contains("orbitRendererDisabled=3", line);
            Assert.Contains("drawIconsNone=4", line);
            Assert.Contains("iconSuppressed=5", line);
        }

        [Fact]
        public void BuildGhostProtoVesselVisibilityState_ExplainsIconBlockers()
        {
            string missingMapObject = GhostMapPresence.BuildGhostProtoVesselVisibilityState(
                hasMapObject: false,
                hasOrbitRenderer: true,
                orbitRendererEnabled: true,
                drawIcons: "ALL",
                nativeIconSuppressed: false,
                rendererForceEnabled: false);
            string forcedRenderer = GhostMapPresence.BuildGhostProtoVesselVisibilityState(
                hasMapObject: true,
                hasOrbitRenderer: true,
                orbitRendererEnabled: true,
                drawIcons: "ALL",
                nativeIconSuppressed: false,
                rendererForceEnabled: true);
            string suppressedIcon = GhostMapPresence.BuildGhostProtoVesselVisibilityState(
                hasMapObject: true,
                hasOrbitRenderer: true,
                orbitRendererEnabled: true,
                drawIcons: "ALL",
                nativeIconSuppressed: true,
                rendererForceEnabled: false);

            Assert.Contains("visibilityReason=map-object-missing", missingMapObject);
            Assert.Contains("rendererForceEnabled=True", forcedRenderer);
            Assert.Contains("visibilityReason=renderer-force-enabled", forcedRenderer);
            Assert.Contains("nativeIconSuppressed=True", suppressedIcon);
            Assert.Contains("visibilityReason=native-icon-suppressed", suppressedIcon);
        }

        // -----------------------------------------------------------------
        // Coordinate audit: the structured line is the single sink that
        // surfaces both the input branch AND the resolved world position.
        // Verify that for a Relative-frame point the line carries both, and
        // for an Absolute-frame point likewise.
        // -----------------------------------------------------------------

        [Fact]
        public void RelativeFrame_DecisionLine_CarriesBranchAndWorldPosAndAnchorPid()
        {
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 0,
                endUT = 200,
                anchorVesselId = 42u,
            };
            var point = new TrajectoryPoint
            {
                ut = 100,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 3.0,
                bodyName = "Kerbin",
            };
            var anchorPos = new Vector3d(0, 0, 0);

            var resolution = GhostMapPresence.ResolveStateVectorWorldPositionPure(
                point,
                section,
                recordingFormatVersion: 6,
                absoluteSurfaceLookup: (lat, lon, alt) => default(Vector3d),
                anchorFound: true,
                anchorWorldPos: anchorPos,
                anchorWorldRot: Quaternion.identity,
                anchorVesselId: 42u);

            // Build the would-be production line manually using the same
            // population logic the create/update paths use. Field shape must
            // include branch=Relative, anchorPid, anchorPos, localOffset,
            // worldPos.
            var f = GhostMapPresence.NewDecisionFields("update-state-vector");
            f.RecordingId = "rec-rel";
            f.RecordingIndex = 5;
            f.VesselName = "Test";
            f.Source = "StateVector";
            f.Branch = GhostMapPresence.MapResolutionBranch(resolution.Branch);
            f.Body = "Kerbin";
            f.WorldPos = resolution.WorldPos;
            f.AnchorPid = resolution.AnchorPid;
            f.AnchorPos = anchorPos;
            f.LocalOffset = new Vector3d(point.latitude, point.longitude, point.altitude);

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("branch=Relative", line);
            Assert.Contains("anchorPid=42", line);
            Assert.Contains("anchorPos=(0.0,0.0,0.0)", line);
            Assert.Contains("localOffset=(1.0,2.0,3.0)", line);
            Assert.Contains("worldPos=", line); // the resolved position must appear
        }

        [Fact]
        public void AbsoluteFrame_DecisionLine_CarriesBranchAndSurfaceWorldPos()
        {
            var sentinel = new Vector3d(1000.0, 2000.0, 3000.0);
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0,
                endUT = 200,
            };
            var point = new TrajectoryPoint
            {
                ut = 100,
                latitude = -0.097,
                longitude = -74.55,
                altitude = 67.0,
                bodyName = "Kerbin",
            };

            var resolution = GhostMapPresence.ResolveStateVectorWorldPositionPure(
                point,
                section,
                recordingFormatVersion: 6,
                absoluteSurfaceLookup: (lat, lon, alt) => sentinel,
                anchorFound: false,
                anchorWorldPos: default(Vector3d),
                anchorWorldRot: Quaternion.identity,
                anchorVesselId: 0u);

            var f = GhostMapPresence.NewDecisionFields("update-state-vector");
            f.RecordingId = "rec-abs";
            f.RecordingIndex = 6;
            f.VesselName = "Test";
            f.Source = "StateVector";
            f.Branch = GhostMapPresence.MapResolutionBranch(resolution.Branch);
            f.Body = "Kerbin";
            f.WorldPos = resolution.WorldPos;

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("branch=Absolute", line);
            Assert.Contains("worldPos=(1000.0,2000.0,3000.0)", line);
            Assert.DoesNotContain("anchorPid=", line);
            Assert.DoesNotContain("anchorPos=", line);
            Assert.DoesNotContain("localOffset=", line);
        }

        // -----------------------------------------------------------------
        // Smoke: the canonical actions every consumer expects appear in the
        // emitted line.
        // -----------------------------------------------------------------

        [Theory]
        [InlineData("create-segment-intent")]
        [InlineData("create-segment-done")]
        [InlineData("create-terminal-orbit-intent")]
        [InlineData("create-terminal-orbit-done")]
        [InlineData("create-state-vector-intent")]
        [InlineData("create-state-vector-done")]
        [InlineData("create-state-vector-skip")]
        [InlineData("create-state-vector-miss")]
        [InlineData("create-dispatch")]
        [InlineData("update-segment")]
        [InlineData("update-state-vector")]
        [InlineData("update-state-vector-soi-change")]
        [InlineData("update-state-vector-skip")]
        [InlineData("update-state-vector-miss")]
        [InlineData("update-terminal-orbit-fallback")]
        [InlineData("update-chain-segment")]
        [InlineData("destroy")]
        [InlineData("destroy-chain")]
        [InlineData("source-resolve")]
        public void Builder_CanonicalActions_RoundTripIntoLine(string action)
        {
            var f = GhostMapPresence.NewDecisionFields(action);
            f.RecordingId = "rec-action";
            f.Source = "StateVector";
            f.Branch = "Absolute";
            f.Body = "Kerbin";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.StartsWith(action + ":", line);
        }

        // -----------------------------------------------------------------
        // P3 review fix (#547): EmitSourceResolveLine builds a structured
        // line through NewDecisionFields and previously left RecordingIndex
        // at the struct default (0), making every source-resolve entry
        // misleadingly log idx=0. The fix threads `recordingIndex` through
        // ResolveMapPresenceGhostSource into EmitSourceResolveLine, with
        // -1 as the "unknown" sentinel for callers that don't have an
        // index in scope.
        // -----------------------------------------------------------------

        [Fact]
        public void Builder_NewDecisionFields_DefaultsRecordingIndexToZero_NoLeakageInProductionLines()
        {
            // Tripwire: NewDecisionFields uses C# 7 struct defaults, so
            // RecordingIndex starts at 0. Any production path that emits
            // a structured line MUST overwrite this with the real index
            // (or the -1 sentinel) before BuildGhostMapDecisionLine runs.
            var f = GhostMapPresence.NewDecisionFields("source-resolve");

            Assert.Equal(0, f.RecordingIndex);
        }

        [Fact]
        public void Builder_RecordingIndexNegativeOne_RendersAsExplicitSentinel()
        {
            // The "unknown" sentinel must round-trip through the line so
            // post-hoc readers can tell idx=-1 (caller had no index) apart
            // from idx=0 (literal recording #0).
            var f = GhostMapPresence.NewDecisionFields("source-resolve");
            f.RecordingId = "rec-unknown-idx";
            f.RecordingIndex = -1;
            f.Source = "None";
            f.Branch = "(n/a)";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("idx=-1", line);
            Assert.DoesNotContain("idx=0 ", line);
        }

        [Fact]
        public void Builder_RecordingIndexNonZero_PropagatesIntoLine()
        {
            // Regression for the P3 review on #547: pre-fix
            // EmitSourceResolveLine never wrote RecordingIndex, so a real
            // index of 7 still printed as idx=0. Production callers now
            // pass `evt.Index` / `idx` through, and the structured line
            // must reflect it.
            var f = GhostMapPresence.NewDecisionFields("source-resolve");
            f.RecordingId = "rec-7";
            f.RecordingIndex = 7;
            f.Source = "Segment";
            f.Branch = "Absolute";
            f.Body = "Kerbin";

            string line = GhostMapPresence.BuildGhostMapDecisionLine(f);

            Assert.Contains("idx=7", line);
            Assert.DoesNotContain("idx=0 ", line);
        }

        // -----------------------------------------------------------------
        // Re-aim effective-segment resolution: the FLIGHT map path now resolves
        // the per-window re-aimed segments through the SAME helper the tracking
        // station uses. These pin the faithful NO-OP contract (the branches that
        // do not touch the live Lambert resolver): a non-re-aim member's flight
        // map orbit source must be byte-identical to the recorded segments, and
        // the covering-segment substitution must return the recorded segment
        // unchanged. The actual re-aim substitution is exercised by the in-game
        // canary (it needs live FlightGlobals bodies).
        // -----------------------------------------------------------------

        private static OrbitSegment HelioSeg()
        {
            return new OrbitSegment
            {
                bodyName = "Sun", startUT = 1000, endUT = 2000, epoch = 1000,
                semiMajorAxis = 1.76e10, eccentricity = 0.2, inclination = 1.0,
                longitudeOfAscendingNode = 10.0, argumentOfPeriapsis = 20.0,
                meanAnomalyAtEpoch = 0.3, isPredicted = false
            };
        }

        [Fact]
        public void ResolveEffectiveMapOrbitSegments_EmptyLoopUnits_ReturnsRecordedReference()
        {
            var recorded = new List<OrbitSegment> { HelioSeg() };

            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, "rec-x", recorded, 5000.0, GhostPlaybackLogic.LoopUnitSet.Empty);

            // Empty loop-unit set => no member is a re-aim owner => faithful: the SAME list reference.
            Assert.Same(recorded, effective);
        }

        [Fact]
        public void ResolveEffectiveMapOrbitSegments_NullOrEmptyRecordingId_ReturnsRecorded()
        {
            var recorded = new List<OrbitSegment> { HelioSeg() };

            Assert.Same(recorded, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, null, recorded, 5000.0, GhostPlaybackLogic.LoopUnitSet.Empty));
            Assert.Same(recorded, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, "", recorded, 5000.0, GhostPlaybackLogic.LoopUnitSet.Empty));
        }

        [Fact]
        public void ResolveEffectiveMapOrbitSegments_NullLoopUnits_ReturnsRecorded()
        {
            var recorded = new List<OrbitSegment> { HelioSeg() };

            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, "rec-x", recorded, 5000.0, null);

            Assert.Same(recorded, effective);
        }

        [Fact]
        public void ResolveEffectiveMapOrbitSegments_WindowOverload_NonReaim_ReturnsRecordedRefAndWindowMinusOne()
        {
            // The window-exposing overload (Step 2) must preserve the reference-equality contract: a
            // non-re-aim member returns the recorded list UNCHANGED with windowIndex = -1 (the ShadowRenderDriver
            // keys its chainHasReaimedSegments flag on ReferenceEquals(effective, recorded), and its cache on
            // the window token).
            var recorded = new List<OrbitSegment> { HelioSeg() };

            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, "rec-x", recorded, 5000.0, GhostPlaybackLogic.LoopUnitSet.Empty, out long windowIndex);

            Assert.Same(recorded, effective);
            Assert.Equal(-1L, windowIndex);
        }

        [Fact]
        public void ResolveEffectiveMapOrbitSegments_WindowOverload_NullRecordingIdOrUnits_ReturnsRecordedAndMinusOne()
        {
            var recorded = new List<OrbitSegment> { HelioSeg() };

            Assert.Same(recorded, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, null, recorded, 5000.0, GhostPlaybackLogic.LoopUnitSet.Empty, out long w1));
            Assert.Equal(-1L, w1);

            Assert.Same(recorded, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, "rec-x", recorded, 5000.0, null, out long w2));
            Assert.Equal(-1L, w2);
        }

        [Fact]
        public void TryResolveReaimedCoveringSegment_FaithfulMember_ReturnsTrueWithRecordedSegment()
        {
            var recorded = new List<OrbitSegment> { HelioSeg() };
            OrbitSegment input = recorded[0];

            // Empty loop-unit set => effective is reference-identical to recorded => the helper must
            // return TRUE (create the ghost) with the caller's recorded segment verbatim (the flight
            // create path stays unchanged for every non-re-aim member).
            bool ok = GhostMapPresence.TryResolveReaimedCoveringSegment(
                0, "rec-x", recorded, 5000.0, 1500.0, GhostPlaybackLogic.LoopUnitSet.Empty,
                input, out OrbitSegment result);

            Assert.True(ok);
            Assert.Equal(input.semiMajorAxis, result.semiMajorAxis, 6);
            Assert.Equal(input.bodyName, result.bodyName);
            Assert.Equal(input.startUT, result.startUT, 6);
        }

        // -----------------------------------------------------------------
        // Warp-aware map-orbit reseed (the Duna-approach blink fix). The orbit line blinks under warp
        // because the rate-limited reseed lags the fast head through short segments. These pin the two
        // pure helpers: the head-left-segment scan and the reseed gate (byte-identical to the timer-only
        // gate at 1x; the warp override only fires while warping AND a head has left its segment).
        // -----------------------------------------------------------------

        [Fact]
        public void AnyGhostHeadLeftAppliedSegment_HeadInsideAllBounds_False()
        {
            GhostMapPresence.ghostOrbitBounds[1] = (100.0, 200.0);
            GhostMapPresence.ghostOrbitBounds[2] = (150.0, 400.0);

            Assert.False(GhostMapPresence.AnyGhostHeadLeftAppliedSegment(175.0));
        }

        [Fact]
        public void AnyGhostHeadLeftAppliedSegment_HeadPastABound_True()
        {
            GhostMapPresence.ghostOrbitBounds[1] = (100.0, 200.0);
            GhostMapPresence.ghostOrbitBounds[2] = (150.0, 400.0);

            // 250 is inside #2 but PAST #1's end -> at least one ghost's head left its segment.
            Assert.True(GhostMapPresence.AnyGhostHeadLeftAppliedSegment(250.0));
            // Before all starts also counts.
            Assert.True(GhostMapPresence.AnyGhostHeadLeftAppliedSegment(50.0));
        }

        [Fact]
        public void AnyGhostHeadLeftAppliedSegment_NoGhosts_False()
        {
            Assert.False(GhostMapPresence.AnyGhostHeadLeftAppliedSegment(1234.0));
        }

        // catches (todo MAP-GHOST-ORBIT-APPLIED-ON-A-TICK): the applied orbit waiting for the next
        // lifecycle tick after the head crossed onto the next conic (a stale piece of the old orbit
        // drawn in the new window), and a level signal that would run the lifecycle every frame for
        // a head that stays past its last conic.
        [Fact]
        public void AnyGhostHeadCrossedAppliedSegmentEdge_FiresOnTheCrossingFrameOnly()
        {
            GhostMapPresence.ghostOrbitBounds[1] = (100.0, 200.0);
            GhostMapPresence.ghostOrbitBounds[2] = (150.0, 400.0);

            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(170.0, 175.0));
            // The head crosses #1's end (inclusive end, as the line patch reads it).
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(199.0, 201.0));
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(200.0, 200.5));
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(199.0, 200.0));
            // Past #1's end and staying there: no edge, no tick every frame.
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(250.0, 251.0));
            // Reaching an applied start going forward.
            GhostMapPresence.ghostOrbitBounds[3] = (500.0, 600.0);
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(499.0, 500.0));
            // A warp step over a whole conic still crosses its end.
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(120.0, 450.0));
            // No previous frame, or a clock that did not move forward: no edge.
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(double.NaN, 201.0));
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(201.0, 199.0));
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(201.0, 201.0));
        }

        // catches (review of #3054): a loop member whose span clock is held at its conic's end
        // (an arrival hold, a loiter freeze) re-applies its bounds in the live frame every tick,
        // so the applied end follows the live clock and read as a crossing on every frame, which
        // ran the whole map lifecycle every frame at 1x for the hold.
        [Fact]
        public void AnyGhostHeadCrossedAppliedSegmentEdge_HeldLoopMember_FiresOnce()
        {
            const uint pid = 7;
            GhostMapPresence.ghostOrbitLoopShiftedPids.Add(pid);
            double live = 5000.0;
            for (int frame = 0; frame < 10; frame++)
            {
                // What a re-apply with effUT frozen at the segment end (300) writes.
                GhostMapPresence.ghostOrbitBounds[pid] = (100.0 + live - 300.0, live);
                Assert.Equal(frame == 0,
                    GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(live, live + 0.02));
                live += 0.02;
            }
            // The same bounds on a ghost that is not loop-shifted do cross.
            GhostMapPresence.ghostOrbitLoopShiftedPids.Remove(pid);
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(live - 0.02, live + 0.02));
        }

        // catches (todo LOOP-MAP-LINE-DARK-AT-JOIN, lane LH-3 run 2026-12-23_2022): a loop's map
        // line dark at 1x from the join of two conics to the next timed reseed, up to half a second.
        [Fact]
        public void AnyGhostHeadCrossedAppliedSegmentEdge_LoopMember_FiresAtEveryJoin()
        {
            const uint pid = 7;
            GhostMapPresence.ghostOrbitLoopShiftedPids.Add(pid);
            GhostMapPresence.ghostOrbitBounds[pid] = (1000.0, 2000.0);
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(1500.0, 1500.02));
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(1999.99, 2000.01));
            // The crossing frame applies the next conic; its own end fires too.
            GhostMapPresence.ghostOrbitBounds[pid] = (2000.0, 3000.0);
            Assert.False(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(2000.01, 2000.03));
            Assert.True(GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(2999.99, 3000.01));
        }

        // catches (todo MAP-LINE-DARK-AFTER-A-BURN, lane FFL-41 run 2026-12-25_0028): the map line dark
        // from the end of a burn to the next timed reseed, up to half a second at 1x.
        [Fact]
        public void AnyGhostHeadReachedItsNextConic_AfterABurn_FiresOnceAtItsStart()
        {
            const uint pid = 7;
            const double shift = 5000.0;
            var orbits = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 100.0, endUT = 200.0 },
                new OrbitSegment { startUT = 220.0, endUT = 300.0 },
                new OrbitSegment { startUT = 320.0, endUT = 400.0 },
            };
            Assert.False(GhostMapPresence.AnyGhostHeadReachedItsNextConic(0.0, 1e9));

            GhostMapPresence.NoteNextConicStart(pid, orbits, 205.0, shift);
            Assert.False(GhostMapPresence.AnyGhostHeadReachedItsNextConic(5205.0, 5219.99));
            Assert.True(GhostMapPresence.AnyGhostHeadReachedItsNextConic(5219.99, 5220.01));
            Assert.False(GhostMapPresence.AnyGhostHeadReachedItsNextConic(5220.01, 5220.03));

            // A ghost that has an applied conic is the edge scan's, not this one's.
            GhostMapPresence.ghostOrbitBounds[pid] = (5220.0, 5300.0);
            Assert.False(GhostMapPresence.AnyGhostHeadReachedItsNextConic(5219.99, 5220.01));
            GhostMapPresence.ghostOrbitBounds.Remove(pid);

            // Past the last orbit there is no next one.
            GhostMapPresence.NoteNextConicStart(pid, orbits, 450.0, shift);
            Assert.False(GhostMapPresence.AnyGhostHeadReachedItsNextConic(0.0, 1e9));
        }

        [Fact]
        public void ShouldRunMapOrbitReseed_HeadCrossedEdge_RunsAtAnyWarp()
        {
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, false,
                clockJumped: false, headCrossedSegmentEdge: true));
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1000.0f, false,
                clockJumped: false, headCrossedSegmentEdge: true));
            Assert.False(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, false,
                clockJumped: false, headCrossedSegmentEdge: false));
        }

        [Fact]
        public void ShouldRunMapOrbitReseed_TimerElapsed_AlwaysRuns()
        {
            // Timer elapsed => run regardless of warp / head state.
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(true, 1.0f, false));
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(true, 100000.0f, false));
        }

        [Fact]
        public void ShouldRunMapOrbitReseed_NotWarping_TimerOnly()
        {
            // At 1x the head-left override never fires (the crossing edge is its own signal).
            Assert.False(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, true));
            Assert.False(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, false));
        }

        [Fact]
        public void ShouldRunMapOrbitReseed_WarpingAndHeadLeft_Runs()
        {
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1000.0f, true));
            // Warping but no head left its segment yet -> wait for the timer.
            Assert.False(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1000.0f, false));
        }

        [Fact]
        public void ShouldRunMapOrbitReseed_ClockJumped_RunsAt1x()
        {
            // V18T (2026-11-01 nightly): a TimeJump at 1x left the applied orbit stale until the
            // 0.5 s timer, and the stale-segment guard blanked the line for 5 frames.
            Assert.True(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, false, clockJumped: true));
            Assert.False(ParsekPlaybackPolicy.ShouldRunMapOrbitReseed(false, 1.0f, false, clockJumped: false));
        }

        [Theory]
        [InlineData(36139.491, 38600.000, 1.0f, true)]   // the V18T TimeJump
        [InlineData(38600.000, 36139.491, 1.0f, true)]   // a jump back (a load, a rewind)
        [InlineData(100.00, 100.02, 1.0f, false)]        // an ordinary 1x frame
        [InlineData(100.00, 100.90, 0.5f, false)]        // a slow frame, still under a second
        [InlineData(100.00, 5000.0, 1000.0f, false)]     // warp: the head-left scan owns it
        public void IsMapClockDiscontinuity_DetectsOnly1xJumps(
            double previousUT, double currentUT, float warpRate, bool expected)
        {
            Assert.Equal(expected,
                ParsekPlaybackPolicy.IsMapClockDiscontinuity(previousUT, currentUT, warpRate));
        }

        [Fact]
        public void IsMapClockDiscontinuity_FirstPassNeverJumps()
        {
            Assert.False(ParsekPlaybackPolicy.IsMapClockDiscontinuity(double.NaN, 38600.0, 1.0f));
        }

        // -----------------------------------------------------------------
        // Warp-scaled reseed cadence (the 2026-06-12 reseed-lag icon jumps at 344x-1000x): the
        // REAL-time reseed interval shrinks under warp so one tick never spans more than
        // MapOrbitReseedMaxGameSecondsPerTick of GAME time. Byte-identical at warp <= 1.
        // -----------------------------------------------------------------

        private const float ReseedBase = 0.5f;

        [Theory]
        [InlineData(1.0f)]
        [InlineData(0.5f)]
        [InlineData(0.0f)]
        [InlineData(-1.0f)]
        [InlineData(float.NaN)]
        public void ResolveMapOrbitReseedIntervalSec_NotWarping_BaseIntervalExactly(float warpRate)
        {
            // Byte-identity pin: at 1x (and every degenerate rate) the cadence is EXACTLY the old
            // fixed base interval — no scaling, no clamping.
            Assert.Equal(ReseedBase,
                ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec(ReseedBase, warpRate));
        }

        [Theory]
        [InlineData(2.0f)]
        [InlineData(10.0f)]
        [InlineData(50.0f)]
        public void ResolveMapOrbitReseedIntervalSec_LowWarp_BaseCadenceAlreadyMeetsBudget(float warpRate)
        {
            // Below budget/base (60x for 30/0.5) the base cadence's game-time span already fits
            // the budget -> unchanged.
            Assert.Equal(ReseedBase,
                ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec(ReseedBase, warpRate));
        }

        [Fact]
        public void ResolveMapOrbitReseedIntervalSec_ThresholdWarp_ContinuousWithBase()
        {
            // At exactly budget/base the two branches meet: no cadence discontinuity.
            float threshold = ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick / ReseedBase;
            Assert.Equal(ReseedBase,
                ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec(ReseedBase, threshold), precision: 6);
        }

        [Theory]
        [InlineData(344.0f)]   // the observed reseed-lag band lower edge (~172 game-s/tick before)
        [InlineData(1000.0f)]  // upper edge (~500 game-s/tick before)
        [InlineData(100000.0f)]
        public void ResolveMapOrbitReseedIntervalSec_HighWarp_GameTimeSpanCapped(float warpRate)
        {
            float interval =
                ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec(ReseedBase, warpRate);

            Assert.True(interval > 0f && interval < ReseedBase);
            // The law's whole point: one tick spans at most the game-time budget.
            Assert.Equal(ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick,
                interval * warpRate, precision: 3);
        }

        [Fact]
        public void ResolveMapOrbitReseedIntervalSec_MonotonicNonIncreasingInWarp()
        {
            float prev = float.MaxValue;
            foreach (float rate in new[] { 1f, 4f, 60f, 100f, 344f, 1000f, 10000f, 100000f })
            {
                float interval =
                    ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec(ReseedBase, rate);
                Assert.True(interval <= prev,
                    $"interval must not grow with warp: rate={rate} interval={interval} prev={prev}");
                prev = interval;
            }
        }

        [Fact]
        public void ClampPendingReseedDeadline_SteadyRate_NoOp()
        {
            // At a steady rate the armed deadline never exceeds now + interval, so the clamp
            // must return it unchanged (1x byte-identity: the pre-fix timer behavior).
            Assert.Equal(100.4f,
                ParsekPlaybackPolicy.ClampPendingReseedDeadline(100.4f, 100.0f, 0.5f), precision: 6);
        }

        [Fact]
        public void ClampPendingReseedDeadline_WarpStepUp_PullsDeadlineIn()
        {
            // A tick armed at low rate (deadline now+0.45) with warp punched to 1000x
            // (current interval 0.03 s) must fire within the NEW game-time budget, not
            // ride out the stale 0.45 s (= ~450 game-s at the new rate).
            Assert.Equal(100.03f,
                ParsekPlaybackPolicy.ClampPendingReseedDeadline(100.45f, 100.0f, 0.03f), precision: 5);
        }

        [Fact]
        public void ClampPendingReseedDeadline_WarpStepDown_KeepsShorterArmedDeadline()
        {
            // A tick armed at extreme warp (deadline now+0.0003) with warp dropped to 1x
            // (interval 0.5 s) keeps its shorter armed deadline: one early reseed, harmless.
            Assert.Equal(100.0003f,
                ParsekPlaybackPolicy.ClampPendingReseedDeadline(100.0003f, 100.0f, 0.5f), precision: 5);
        }

        // -----------------------------------------------------------------
        // ShouldAssertTerminalOrbitBoundClamp — positive deorbit-clamp
        // assertion gate (proves the orbit proto was retired AT its last
        // recorded orbit bound, not driven past the deorbit).
        // -----------------------------------------------------------------

        [Theory]
        [InlineData("left-orbit-segments")]      // flight-scene terminal handoff
        [InlineData("tracking-station-expired")] // tracking-station terminal handoff
        public void ShouldAssertTerminalOrbitBoundClamp_TerminalReasonWithBounds_AssertsOvershoot(string reason)
        {
            bool assert = GhostMapPresence.ShouldAssertTerminalOrbitBoundClamp(
                reason, hadOrbitBounds: true, boundEndUT: 1000.0, liveUT: 1002.5,
                out double overshoot);

            Assert.True(assert);
            Assert.Equal(2.5, overshoot, 6); // liveUT - boundEndUT
        }

        [Theory]
        [InlineData("gap-between-orbit-segments")]          // mid-recording gap, orbit segments still ahead
        [InlineData("tracking-station-committed-null")]     // bookkeeping teardown (no committed list)
        [InlineData("tracking-station-index-stale")]        // bookkeeping teardown (stale index)
        [InlineData("tracking-station-recording-missing")]  // degenerate teardown (rec == null)
        [InlineData("mission-loop-out-of-window")]
        [InlineData("tracking-station-state-vector-expired")]
        [InlineData("tracking-station-spawned-real-vessel")]
        [InlineData("chain-segment-replaced")]
        public void ShouldAssertTerminalOrbitBoundClamp_NonTerminalReason_DoesNotAssert(string reason)
        {
            // ONLY the two genuine terminal-orbit handoffs (left-orbit-segments / tracking-station-expired)
            // may trigger the positive clamp assertion. Every bookkeeping / degenerate / non-terminal
            // teardown must be excluded so the "did not overshoot the deorbit" line is never misleading.
            Assert.False(GhostMapPresence.ShouldAssertTerminalOrbitBoundClamp(
                reason, hadOrbitBounds: true, boundEndUT: 1000.0, liveUT: 1002.5, out double overshoot));
            Assert.True(double.IsNaN(overshoot));
        }

        [Fact]
        public void ShouldAssertTerminalOrbitBoundClamp_NoOrbitBounds_DoesNotAssert()
        {
            // A state-vector ghost (no segment bounds) carries no deorbit bound to clamp against.
            Assert.False(GhostMapPresence.ShouldAssertTerminalOrbitBoundClamp(
                "tracking-station-expired", hadOrbitBounds: false, boundEndUT: double.NaN, liveUT: 1002.5,
                out double overshoot));
            Assert.True(double.IsNaN(overshoot));
        }

        [Theory]
        [InlineData(double.NaN, 1002.5)]
        [InlineData(1000.0, double.PositiveInfinity)]
        public void ShouldAssertTerminalOrbitBoundClamp_NonFiniteInputs_DoNotAssert(double boundEndUT, double liveUT)
        {
            Assert.False(GhostMapPresence.ShouldAssertTerminalOrbitBoundClamp(
                "left-orbit-segments", hadOrbitBounds: true, boundEndUT, liveUT, out double overshoot));
            Assert.True(double.IsNaN(overshoot));
        }
    }
}
