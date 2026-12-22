using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class SceneExitFinalizationIntegrationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SceneExitFinalizationIntegrationTests()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_SubSurfaceStart_AppliesEvenWithNoSegments()
        {
            // Regression for the playtest where the booster's extrapolator
            // classified terminal=Destroyed via SubSurfaceStart but the
            // finalizer's applied check returned false (no segments, UT not
            // advanced past recording.EndUT) and the caller overwrote with
            // SUB_ORBITAL from v.situation. SubSurfaceStart must force-apply.
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 375.9,
                recordingEndUT: 375.9, // no advancement
                failureReason: ExtrapolationFailureReason.SubSurfaceStart));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_SubSurfaceStart_AppliesEvenIfTerminalUtNotAdvanced()
        {
            // terminalUT < recording.EndUT: guard still force-applies.
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 200.0,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.SubSurfaceStart));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_NoSolverStart_AppliesEvenWithNoSegments()
        {
            // The site-2 frame fix (calibration run 2026-08-04_2142) moved half of the
            // destroyed-vessel population off SubSurfaceStart and onto NoSolverStart. The
            // carve-out has to cover BOTH, or that half loses its Destroyed verdict to
            // DetermineTerminalState(v.situation, v)'s SUB_ORBITAL - the exact regression
            // the two cells above exist to prevent.
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 375.9,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.NoSolverStart));
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 200.0,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.NoSolverStart));

            Assert.True(IncompleteBallisticSceneExitFinalizer.IsDestroyedVesselStartFingerprint(
                ExtrapolationFailureReason.NoSolverStart));
            Assert.True(IncompleteBallisticSceneExitFinalizer.IsDestroyedVesselStartFingerprint(
                ExtrapolationFailureReason.SubSurfaceStart));
            Assert.False(IncompleteBallisticSceneExitFinalizer.IsDestroyedVesselStartFingerprint(
                ExtrapolationFailureReason.DegenerateStateVector));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_SegmentsAppended_Applies()
        {
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 3,
                terminalUT: 200.0,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.None));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_TerminalUtAdvanced_Applies()
        {
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 500.0,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.None));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_NoSegmentsNoAdvancement_DoesNotApply()
        {
            // Pre-existing idempotence guard: extrapolator ran but produced no
            // new data and didn't extend the timeline. Don't touch the recording.
            Assert.False(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 200.0,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.None));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_NanTerminalUt_DoesNotApply()
        {
            Assert.False(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: double.NaN,
                recordingEndUT: 375.9,
                failureReason: ExtrapolationFailureReason.None));
        }

        [Fact]
        public void ShouldApplyExtrapolatorResult_NanRecordingEndUt_AppliesWithFiniteTerminal()
        {
            // Fresh recording with no prior EndUT: any finite terminalUT applies.
            Assert.True(IncompleteBallisticSceneExitFinalizer.ShouldApplyExtrapolatorResult(
                appendedSegmentCount: 0,
                terminalUT: 100.0,
                recordingEndUT: double.NaN,
                failureReason: ExtrapolationFailureReason.None));
        }

        [Fact]
        public void TryReseedFirstPredictedTailSegmentFromRecordedAnchor_UsesLastBodyFixedPrimaryPoint()
        {
            var rec = new Recording { RecordingId = "scene-exit-tail-reseed" };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 111.0,
                latitude = 999.0,
                longitude = 999.0,
                altitude = 999.0,
                bodyName = "Kerbin",
                velocity = new Vector3(9f, 9f, 9f)
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 112.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 111.0,
                        latitude = 1.0,
                        longitude = 2.0,
                        altitude = 3.0,
                        bodyName = "Kerbin",
                        velocity = new Vector3(1f, 1f, 1f)
                    }
                },
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 110.0,
                        latitude = 4.0,
                        longitude = 5.0,
                        altitude = 65000.0,
                        bodyName = "Kerbin",
                        velocity = new Vector3(10f, 20f, 30f)
                    }
                }
            });
            var segments = new List<OrbitSegment>
            {
                MakePredictedSegmentForReseedTest(112.0, 500.0)
            };

            bool applied = IncompleteBallisticSceneExitFinalizer
                .TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
                    rec,
                    segments,
                    (TrajectoryPoint anchorPoint,
                        OrbitSegment originalSegment,
                        out OrbitSegment reseededSegment,
                        out double rawOffsetMeters,
                        out double residualOffsetMeters,
                        out string reason) =>
                    {
                        Assert.Equal(110.0, anchorPoint.ut, precision: 3);
                        Assert.Equal(65000.0, anchorPoint.altitude, precision: 3);
                        reseededSegment = originalSegment;
                        reseededSegment.semiMajorAxis = 812345.0;
                        rawOffsetMeters = 40.0;
                        residualOffsetMeters = 0.25;
                        reason = "test-builder";
                        return true;
                    },
                    out PredictedTailReseedDiagnostics diagnostics);

            Assert.True(applied);
            Assert.Equal(110.0, segments[0].startUT, precision: 3);
            Assert.Equal(500.0, segments[0].endUT, precision: 3);
            Assert.Equal(812345.0, segments[0].semiMajorAxis, precision: 3);
            Assert.Equal("TrackSection[0].bodyFixedFrames", diagnostics.AnchorSource);
            Assert.Equal(2.0, diagnostics.GapSeconds, precision: 3);
            Assert.Equal(40.0, diagnostics.RawOffsetMeters, precision: 3);
            Assert.Equal(0.25, diagnostics.ResidualOffsetMeters, precision: 3);
        }

        [Fact]
        public void TryReseedFirstPredictedTailSegmentFromRecordedAnchor_DistantAnchor_ReturnsFalse()
        {
            var rec = new Recording { RecordingId = "scene-exit-tail-reseed-distant" };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 65000.0,
                bodyName = "Kerbin",
                velocity = new Vector3(10f, 20f, 30f)
            });
            var segments = new List<OrbitSegment>
            {
                MakePredictedSegmentForReseedTest(112.0, 500.0)
            };

            bool applied = IncompleteBallisticSceneExitFinalizer
                .TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
                    rec,
                    segments,
                    (TrajectoryPoint anchorPoint,
                        OrbitSegment originalSegment,
                        out OrbitSegment reseededSegment,
                        out double rawOffsetMeters,
                        out double residualOffsetMeters,
                        out string reason) =>
                    {
                        reseededSegment = originalSegment;
                        rawOffsetMeters = 0.0;
                        residualOffsetMeters = 0.0;
                        reason = "should-not-run";
                        return true;
                    },
                    out PredictedTailReseedDiagnostics diagnostics);

            Assert.False(applied);
            Assert.Equal("anchor-point-missing", diagnostics.Reason);
            Assert.Equal(112.0, segments[0].startUT, precision: 3);
        }

        // Mirror direction of the two cells above: a recording with NO TrackSections at
        // all falls through to the flat `Recording.Points` list. The only committed
        // no-sections fixture (the distant-anchor cell) fails at anchor-point-missing by
        // design, so deleting the Points else-branch in the anchor search leaves the
        // suite green while every section-less recording silently loses its reseed.
        [Fact]
        public void TryReseedFirstPredictedTailSegmentFromRecordedAnchor_PointsFallback_ReseedsFromLastFlatPoint()
        {
            var rec = new Recording { RecordingId = "scene-exit-tail-reseed-points" };
            // Two in-window flat points: the search keeps the LATEST one (110), so the
            // cell also pins the best-candidate walk, not just the branch being entered.
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 108.0,
                latitude = 7.0,
                longitude = 8.0,
                altitude = 64000.0,
                bodyName = "Kerbin",
                velocity = new Vector3(5f, 5f, 5f)
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 110.0,
                latitude = 4.0,
                longitude = 5.0,
                altitude = 65000.0,
                bodyName = "Kerbin",
                velocity = new Vector3(10f, 20f, 30f)
            });
            Assert.Empty(rec.TrackSections);
            var segments = new List<OrbitSegment>
            {
                MakePredictedSegmentForReseedTest(112.0, 500.0)
            };

            bool applied = IncompleteBallisticSceneExitFinalizer
                .TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
                    rec,
                    segments,
                    (TrajectoryPoint anchorPoint,
                        OrbitSegment originalSegment,
                        out OrbitSegment reseededSegment,
                        out double rawOffsetMeters,
                        out double residualOffsetMeters,
                        out string reason) =>
                    {
                        Assert.Equal(110.0, anchorPoint.ut, precision: 3);
                        Assert.Equal(65000.0, anchorPoint.altitude, precision: 3);
                        reseededSegment = originalSegment;
                        reseededSegment.semiMajorAxis = 733333.0;
                        rawOffsetMeters = 12.0;
                        residualOffsetMeters = 0.5;
                        reason = "test-builder-points";
                        return true;
                    },
                    out PredictedTailReseedDiagnostics diagnostics);

            Assert.True(applied);
            Assert.Equal("Points", diagnostics.AnchorSource);
            Assert.Equal(110.0, diagnostics.AnchorUT, precision: 3);
            Assert.Equal(2.0, diagnostics.GapSeconds, precision: 3);
            Assert.Equal(110.0, segments[0].startUT, precision: 3);
            Assert.Equal(500.0, segments[0].endUT, precision: 3);
            Assert.Equal(733333.0, segments[0].semiMajorAxis, precision: 3);
        }

        // A parent-anchored recording with no closed section: its flat points mirror the
        // recorder's still-open Relative section, so they are anchor-local metre offsets and
        // the anchor search must not reseed a predicted tail from them.
        [Fact]
        public void TryReseedFirstPredictedTailSegmentFromRecordedAnchor_ParentAnchoredFlatPoints_Refused()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-tail-reseed-parent-anchored-points",
                ParentAnchorRecordingId = "parent-rec"
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 110.0,
                latitude = 0.0,
                longitude = -0.455,
                altitude = 0.0,
                bodyName = "Kerbin",
                velocity = new Vector3(10f, 20f, 30f)
            });
            var segments = new List<OrbitSegment>
            {
                MakePredictedSegmentForReseedTest(112.0, 500.0)
            };
            bool builderCalled = false;

            bool applied = IncompleteBallisticSceneExitFinalizer
                .TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
                    rec,
                    segments,
                    (TrajectoryPoint anchorPoint,
                        OrbitSegment originalSegment,
                        out OrbitSegment reseededSegment,
                        out double rawOffsetMeters,
                        out double residualOffsetMeters,
                        out string reason) =>
                    {
                        builderCalled = true;
                        reseededSegment = originalSegment;
                        rawOffsetMeters = 0.0;
                        residualOffsetMeters = 0.0;
                        reason = "unexpected";
                        return true;
                    },
                    out PredictedTailReseedDiagnostics diagnostics);

            Assert.False(applied);
            Assert.False(builderCalled);
            Assert.Equal(112.0, segments[0].startUT, precision: 3);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("refused flat Points for parent-anchored recording")
                && l.Contains("rec=scene-exit-tail-reseed-parent-anchored-points")
                && l.Contains("reader=predicted-tail-anchor"));
        }

        // FINALIZER-READS-UNFLUSHED-RELATIVE-POINTS: a NON-parent-anchored background vessel
        // in Relative mode (nearest-anchor search) before its first flush. Its flat Points
        // carry the anchor-local offset (altitude 0.0 here) and the open section's
        // bodyFixedFrames the real position (305.7 m). The raw recording still reads the flat
        // list (the flat-list guard is parent-anchored only); the refresh view reads the
        // section in its own frame.
        [Fact]
        public void RecordedPointReaders_UnflushedRelativeSectionView_ReadBodyFixedShadowNotFlatOffset()
        {
            var rec = new Recording
            {
                RecordingId = "bg-nearest-anchor-relative",
                ExplicitStartUT = 31.10,
                ExplicitEndUT = 31.14
            };
            var openSection = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 31.10,
                anchorRecordingId = "nearest-anchor-rec",
                frames = new List<TrajectoryPoint>(),
                bodyFixedFrames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>()
            };
            double[] uts = { 31.10, 31.12, 31.14 };
            for (int i = 0; i < uts.Length; i++)
            {
                var offset = new TrajectoryPoint
                {
                    ut = uts[i],
                    bodyName = "Kerbin",
                    latitude = 0.0,
                    longitude = -0.455,
                    altitude = 0.0,
                    velocity = new Vector3(-76.37f, -0.17f, 51.99f)
                };
                rec.Points.Add(offset);
                openSection.frames.Add(offset);
                openSection.bodyFixedFrames.Add(new TrajectoryPoint
                {
                    ut = uts[i],
                    bodyName = "Kerbin",
                    latitude = -0.0972,
                    longitude = -74.5577,
                    altitude = 305.7 - i,
                    velocity = new Vector3(-76.37f, -0.17f, 51.99f)
                });
            }
            OrbitSegment segment = MakePredictedSegmentForReseedTest(31.20, 200.0);

            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindRecordedPredictedTailAnchorPoint(
                rec, segment, 1.0, out TrajectoryPoint rawAnchor, out string rawSource, out _));
            Assert.Equal("Points", rawSource);
            Assert.Equal(0.0, rawAnchor.altitude);

            List<TrackSection> unflushed = RecordingFinalizationCacheProducer.CollectUnflushedTrackSections(
                null, openSectionActive: true, openSection: openSection);
            Recording view = RecordingFinalizationCacheProducer.WithUnflushedTrackSections(rec, unflushed);

            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindRecordedPredictedTailAnchorPoint(
                view, segment, 1.0, out TrajectoryPoint anchor, out string source, out double gap));
            Assert.Equal("TrackSection[0].bodyFixedFrames", source);
            Assert.Equal(31.14, anchor.ut, 6);
            Assert.Equal(303.7, anchor.altitude, 6);
            Assert.Equal(0.06, gap, 6);

            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindRecordedPointPredecessor(
                view, anchor, out TrajectoryPoint previous));
            Assert.Equal(31.12, previous.ut, 6);
            Assert.Equal(304.7, previous.altitude, 6);
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindRecordedPointSuccessor(
                view, openSection.bodyFixedFrames[0], out TrajectoryPoint next));
            Assert.Equal(304.7, next.altitude, 6);

            // The view is read-only: the recording itself still has no flushed section.
            Assert.Empty(rec.TrackSections);
            Assert.Equal(3, rec.Points.Count);
        }

        [Fact]
        public void CanReadFlatPointsAsBodyFixed_OnlyForRecordingsWithoutParentAnchor()
        {
            Assert.False(IncompleteBallisticSceneExitFinalizer.CanReadFlatPointsAsBodyFixed(null));
            Assert.True(IncompleteBallisticSceneExitFinalizer.CanReadFlatPointsAsBodyFixed(
                new Recording { RecordingId = "plain" }));
            Assert.False(IncompleteBallisticSceneExitFinalizer.CanReadFlatPointsAsBodyFixed(
                new Recording { RecordingId = "debris", ParentAnchorRecordingId = "p", IsDebris = true }));
            // Controlled-decoupled children carry the same contract with IsDebris=false.
            Assert.False(IncompleteBallisticSceneExitFinalizer.CanReadFlatPointsAsBodyFixed(
                new Recording { RecordingId = "child", ParentAnchorRecordingId = "p", IsDebris = false }));
        }

        [Fact]
        public void ResetLifecycleDiagnostics_AllowsFreshSubSurfaceClassificationLog()
        {
            Assert.True(IncompleteBallisticSceneExitFinalizer.LogSubSurfaceDestroyedClassificationOnce(
                "rec-reset-lifecycle",
                500.0,
                "Kerbin",
                -599979.0,
                BallisticExtrapolator.SubSurfaceDestroyedAltitude));
            Assert.False(IncompleteBallisticSceneExitFinalizer.LogSubSurfaceDestroyedClassificationOnce(
                "rec-reset-lifecycle",
                500.0,
                "Kerbin",
                -599979.0,
                BallisticExtrapolator.SubSurfaceDestroyedAltitude));

            IncompleteBallisticSceneExitFinalizer.ResetLifecycleDiagnostics();

            Assert.True(IncompleteBallisticSceneExitFinalizer.LogSubSurfaceDestroyedClassificationOnce(
                "rec-reset-lifecycle",
                500.0,
                "Kerbin",
                -599979.0,
                BallisticExtrapolator.SubSurfaceDestroyedAltitude));
            Assert.Equal(2, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=rec-reset-lifecycle"));
        }

        [Fact]
        public void SubSurfaceClassification_BackgroundPath_LogsAtVerboseNotWarn()
        {
            // warnOnSubSurfaceStart: false is the background / periodic-refresh path,
            // where a sub-surface Destroyed verdict is a self-correcting transient
            // (solver torn down at the backgrounding frame). It must NOT emit a WARN
            // or the INFO "classified Destroyed" line (only Verbose), so it stops
            // spamming the log with a misleading "600 km underground" message.
            Assert.True(IncompleteBallisticSceneExitFinalizer.LogSubSurfaceDestroyedClassificationOnce(
                "rec-bg-quiet",
                500.0,
                "Kerbin",
                -599979.0,
                BallisticExtrapolator.SubSurfaceDestroyedAltitude,
                warnOnSubSurfaceStart: false));

            Assert.Equal(0, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=rec-bg-quiet"));
            Assert.Equal(0, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "classified Destroyed by sub-surface path",
                "rec=rec-bg-quiet"));
        }

        [Fact]
        public void SubSurfaceClassification_SceneExitPath_StillLogsAtWarn()
        {
            // The default (warnOnSubSurfaceStart: true) one-shot scene-exit path keeps
            // the authoritative WARN; only the background path is downgraded.
            Assert.True(IncompleteBallisticSceneExitFinalizer.LogSubSurfaceDestroyedClassificationOnce(
                "rec-sceneexit-warn",
                500.0,
                "Kerbin",
                -599979.0,
                BallisticExtrapolator.SubSurfaceDestroyedAltitude,
                warnOnSubSurfaceStart: true));

            Assert.Equal(1, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=rec-sceneexit-warn"));
        }

        [Fact]
        public void TryApply_AlreadyDestroyed_DoesNotReapplyOrMutateTerminal()
        {
            int finalizeCalls = 0;
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    finalizeCalls++;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = finalizeCalls == 1 ? 180.0 : 250.0,
                        terminalOrbit = new RecordingFinalizationTerminalOrbit
                        {
                            bodyName = finalizeCalls == 1 ? "Mun" : "Eve",
                            semiMajorAxis = finalizeCalls == 1 ? 250000.0 : 999999.0
                        }
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-destroyed-idempotent",
                ExplicitEndUT = 100.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            bool firstApplied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 120.0,
                logContext: "SceneExitTests");
            bool secondApplied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 120.0,
                logContext: "SceneExitTests");

            Assert.True(firstApplied);
            Assert.False(secondApplied);
            Assert.Equal(1, finalizeCalls);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Equal("Mun", rec.TerminalOrbitBody);
            Assert.Equal(250000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]") &&
                l.Contains("already classified Destroyed at terminalUT=180.0") &&
                l.Contains("scene-exit-destroyed-idempotent") &&
                l.Contains("skipping re-run"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SceneExitHook_AppendsTailAndExtendsEndUT()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 420.0,
                        patchedSegmentCount = 1,
                        extrapolatedSegmentCount = 1,
                        vesselSnapshot = MakeSnapshot("ORBITING"),
                        ghostVisualSnapshot = MakeSnapshot("ORBITING"),
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = 110.0,
                                endUT = 200.0,
                                semiMajorAxis = 710000.0,
                                eccentricity = 0.12,
                                inclination = 1.0
                            },
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = 200.0,
                                endUT = 420.0,
                                semiMajorAxis = 910000.0,
                                eccentricity = 0.23,
                                inclination = 2.0
                            }
                        }
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-tail",
                VesselName = "Tail Test",
                VesselPersistentId = 0,
                ChildBranchPointId = null,
                ExplicitEndUT = double.NaN
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 110.0,
                semiMajorAxis = 650000.0,
                eccentricity = 0.05,
                inclination = 0.5
            });

            bool extended = ParsekFlight.FinalizeIndividualRecording(rec, commitUT: 200.0, isSceneExit: true);

            Assert.True(extended);
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Equal(420.0, rec.ExplicitEndUT);
            Assert.Equal(420.0, rec.EndUT);
            Assert.Equal(3, rec.OrbitSegments.Count);
            Assert.NotNull(rec.VesselSnapshot);
            Assert.NotNull(rec.GhostVisualSnapshot);
            Assert.Equal("ORBITING", rec.VesselSnapshot.GetValue("sit"));
            Assert.Equal("Kerbin", rec.TerminalOrbitBody);
            Assert.Equal(910000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Equal(0.23, rec.TerminalOrbitEccentricity);
            Assert.True(rec.FilesDirty);
            Assert.DoesNotContain(logLines, l => l.Contains("inferred") && l.Contains("scene-exit-tail"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][Extrapolator]") &&
                l.Contains("scene-exit finalization applied to 'scene-exit-tail'") &&
                l.Contains("patched=1") &&
                l.Contains("extrapolated=1"));
        }

        [Fact]
        public void EnsureActiveRecordingTerminalState_SceneExitHook_ExtendsActiveNonLeafLifetime()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    recording.TerminalOrbitBody = "Mun";
                    recording.TerminalOrbitSemiMajorAxis = 255000.0;
                    recording.TerminalOrbitEccentricity = 0.04;
                    recording.TerminalOrbitInclination = 6.0;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 350.0,
                        patchedSegmentCount = 1,
                        extrapolatedSegmentCount = 0,
                        vesselSnapshot = MakeSnapshot("ORBITING"),
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = 150.0,
                                endUT = 350.0,
                                semiMajorAxis = 700000.0,
                                eccentricity = 0.01,
                                inclination = 5.0
                            }
                        }
                    };
                    return true;
                };

            var tree = new RecordingTree { TreeName = "Scene Exit Tree" };
            var active = new Recording
            {
                RecordingId = "active-tail",
                VesselPersistentId = 0,
                ChildBranchPointId = "bp-1",
                ExplicitEndUT = 120.0
            };
            active.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 150.0,
                semiMajorAxis = 700000.0,
                eccentricity = 0.1
            });
            tree.Recordings[active.RecordingId] = active;
            tree.ActiveRecordingId = active.RecordingId;

            bool extended = ParsekFlight.EnsureActiveRecordingTerminalState(
                tree,
                isSceneExit: true,
                commitUT: 200.0);

            Assert.True(extended);
            Assert.Equal(TerminalState.Orbiting, active.TerminalStateValue);
            Assert.Equal(350.0, active.ExplicitEndUT);
            Assert.Equal(350.0, active.EndUT);
            Assert.Equal("Mun", active.TerminalOrbitBody);
            Assert.Equal(255000.0, active.TerminalOrbitSemiMajorAxis);
            Assert.True(active.FilesDirty);
            Assert.NotNull(active.VesselSnapshot);
            Assert.Equal("ORBITING", active.VesselSnapshot.GetValue("sit"));
            Assert.Contains(logLines, l =>
                l.Contains("preserving scene-exit terminal orbit") &&
                l.Contains("active-tail"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SceneExitHook_SurfaceEndpointPopulatesSurfaceMetadata()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Landed,
                        terminalUT = 260.0,
                        vesselSnapshot = MakeSnapshot("LANDED"),
                        terminalPosition = new SurfacePosition
                        {
                            body = "Kerbin",
                            latitude = 1.25,
                            longitude = -74.5,
                            altitude = 12.0,
                            rotation = UnityEngine.Quaternion.identity,
                            situation = SurfaceSituation.Landed
                        },
                        terrainHeightAtEnd = 8.5
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-landed",
                VesselName = "Tail Test",
                VesselPersistentId = 0,
                ChildBranchPointId = null,
                ExplicitEndUT = double.NaN,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = 0.0,
                    longitude = 0.0,
                    altitude = 999.0,
                    rotation = UnityEngine.Quaternion.identity,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 999.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.True(skipLiveResnapshot);
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.Equal(260.0, rec.ExplicitEndUT);
            Assert.True(rec.TerminalPosition.HasValue);
            Assert.Equal(12.0, rec.TerminalPosition.Value.altitude);
            Assert.Equal(8.5, rec.TerrainHeightAtEnd);
            Assert.NotNull(rec.VesselSnapshot);
            Assert.Equal("LANDED", rec.VesselSnapshot.GetValue("sit"));
        }

        [Fact]
        public void FinalizeIndividualRecording_GhostOnlySnapshot_DoesNotSuppressLiveResnapshot()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 280.0,
                        ghostVisualSnapshot = MakeSnapshot("ORBITING")
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-ghost-only",
                VesselPersistentId = 0,
                ChildBranchPointId = null
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.False(skipLiveResnapshot);
            Assert.Null(rec.VesselSnapshot);
            Assert.NotNull(rec.GhostVisualSnapshot);
            Assert.Contains(logLines, l =>
                l.Contains("applied ghost-only scene-exit finalization") &&
                l.Contains("scene-exit-ghost-only"));
        }

        [Fact]
        public void FinalizeIndividualRecording_CacheFallback_AppliesWhenVesselMissing()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-cache-missing",
                VesselName = "Cached Tail",
                VesselPersistentId = 42,
                ChildBranchPointId = null,
                ExplicitEndUT = double.NaN
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            RecordingFinalizationCache cache = MakeDestroyedCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                terminalUT: 180.0);

            bool extended = ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: true,
                finalizationCache: cache);

            Assert.False(extended);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Single(rec.OrbitSegments);
            Assert.True(rec.OrbitSegments[0].isPredicted);
            Assert.Equal(100.0, rec.OrbitSegments[0].startUT);
            Assert.Equal(180.0, rec.OrbitSegments[0].endUT);
            Assert.True(rec.FilesDirty);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][FinalizerCache]") &&
                l.Contains("Apply accepted") &&
                l.Contains("consumer=FinalizeIndividualRecording") &&
                l.Contains("Cached Tail"));
            Assert.Contains(logLines, l =>
                l.Contains("Finalization source=cache") &&
                l.Contains("consumer=FinalizeIndividualRecording") &&
                l.Contains("Cached Tail"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("inferred") && l.Contains("scene-exit-cache-missing"));
        }

        [Fact]
        public void FinalizeIndividualRecording_StaleCacheFallback_AppliesAndWarnsWhenVesselMissing()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-stale-cache",
                VesselName = "Stale Cached Tail",
                VesselPersistentId = 43,
                ChildBranchPointId = null,
                ExplicitEndUT = double.NaN
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            RecordingFinalizationCache cache = MakeDestroyedCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                terminalUT: 180.0);
            cache.Status = FinalizationCacheStatus.Stale;
            cache.CachedAtUT = 105.0;

            bool extended = ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: true,
                finalizationCache: cache);

            Assert.False(extended);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Flight]") &&
                l.Contains("Finalization source=cache applied stale cache") &&
                l.Contains("consumer=FinalizeIndividualRecording") &&
                l.Contains("Stale Cached Tail"));
        }

        [Fact]
        public void FinalizeIndividualRecording_CacheRejected_FallsBackToTrajectoryInference()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-cache-rejected",
                VesselName = "Rejected Cache",
                VesselPersistentId = 44,
                ChildBranchPointId = null,
                ExplicitEndUT = double.NaN
            };
            // Bug 2 fix: trajectory must have >= 2 points so the inference is not
            // skipped by HasOnlySubOrbitalFallbackEvidence. Pre-fix this test only
            // had 1 point and relied on the (now-removed) implicit SubOrbital
            // default for single high-altitude payloads.
            rec.Points.Add(new TrajectoryPoint { ut = 90.0, altitude = 4000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            RecordingFinalizationCache cache = MakeDestroyedCache(
                "other-recording",
                rec.VesselPersistentId,
                terminalUT: 180.0);

            bool extended = ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: true,
                finalizationCache: cache);

            Assert.False(extended);
            Assert.Equal(TerminalState.SubOrbital, rec.TerminalStateValue);
            Assert.Equal(100.0, rec.ExplicitEndUT);
            Assert.Empty(rec.OrbitSegments);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][FinalizerCache]") &&
                l.Contains("Apply rejected") &&
                l.Contains("reason=RejectedMismatchedRecording") &&
                l.Contains("consumer=FinalizeIndividualRecording"));
            Assert.Contains(logLines, l =>
                l.Contains("inferred SubOrbital from trajectory") &&
                l.Contains("scene-exit-cache-rejected"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Finalization source=cache") && l.Contains("Rejected Cache"));
        }

        [Fact]
        public void FinalizeIndividualRecording_LiveSceneExitFinalizerWinsOverCache()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 300.0,
                        patchedSegmentCount = 1,
                        extrapolatedSegmentCount = 0,
                        vesselSnapshot = MakeSnapshot("ORBITING"),
                        terminalOrbit = new RecordingFinalizationTerminalOrbit
                        {
                            bodyName = "Kerbin",
                            semiMajorAxis = 900000.0,
                            eccentricity = 0.02,
                            inclination = 1.5,
                            epoch = 300.0
                        },
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = 100.0,
                                endUT = 300.0,
                                semiMajorAxis = 900000.0,
                                eccentricity = 0.02,
                                inclination = 1.5,
                                isPredicted = true
                            }
                        }
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-live-wins",
                VesselName = "Live Winner",
                VesselPersistentId = 0,
                ChildBranchPointId = null
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });
            RecordingFinalizationCache cache = MakeDestroyedCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                terminalUT: 180.0);

            bool extended = ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: true,
                finalizationCache: cache);

            Assert.True(extended);
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Equal(300.0, rec.ExplicitEndUT);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(300.0, rec.OrbitSegments[0].endUT);
            Assert.Equal("Kerbin", rec.TerminalOrbitBody);
            Assert.Equal(900000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Parsek][INFO][FinalizerCache]") &&
                l.Contains("Apply accepted") &&
                l.Contains("scene-exit-live-wins"));
        }

        [Fact]
        public void EnsureActiveRecordingTerminalState_CacheFallback_AppliesWhenVesselMissing()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var tree = new RecordingTree { TreeName = "Cache Fallback Tree" };
            var active = new Recording
            {
                RecordingId = "active-cache-missing",
                VesselName = "Active Cached",
                VesselPersistentId = 84,
                ChildBranchPointId = "bp-1",
                ExplicitEndUT = 100.0
            };
            active.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 10000.0, bodyName = "Kerbin" });
            tree.Recordings[active.RecordingId] = active;
            tree.ActiveRecordingId = active.RecordingId;

            RecordingFinalizationCache cache = MakeDestroyedCache(
                active.RecordingId,
                active.VesselPersistentId,
                terminalUT: 165.0);

            bool extended = ParsekFlight.EnsureActiveRecordingTerminalState(
                tree,
                isSceneExit: true,
                commitUT: 120.0,
                finalizationCache: cache);

            Assert.False(extended);
            Assert.Equal(TerminalState.Destroyed, active.TerminalStateValue);
            Assert.Equal(165.0, active.ExplicitEndUT);
            Assert.Single(active.OrbitSegments);
            Assert.True(active.OrbitSegments[0].isPredicted);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][FinalizerCache]") &&
                l.Contains("Apply accepted") &&
                l.Contains("consumer=EnsureActiveRecordingTerminalState") &&
                l.Contains("Active Cached"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("inferred") && l.Contains("active-cache-missing"));
        }

        [Fact]
        public void HasFallbackCandidateCache_RequiresCacheAndMissingVessel()
        {
            var stable = new RecordingFinalizationCache
            {
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 120.0
            };
            var synthetic = new RecordingFinalizationCache
            {
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 120.0
            };
            var predictedStable = new RecordingFinalizationCache
            {
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 180.0,
                PredictedSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Kerbin",
                        startUT = 100.0,
                        endUT = 180.0,
                        semiMajorAxis = 800000.0
                    }
                }
            };

            Assert.False(ParsekFlight.HasFallbackCandidateCache(null, vesselMissing: true));
            Assert.False(ParsekFlight.HasFallbackCandidateCache(stable, vesselMissing: false));
            Assert.True(ParsekFlight.HasFallbackCandidateCache(stable, vesselMissing: true));
            Assert.False(ParsekFlight.HasFallbackCandidateCache(synthetic, vesselMissing: false));
            Assert.False(ParsekFlight.HasFallbackCandidateCache(predictedStable, vesselMissing: false));
            Assert.True(ParsekFlight.HasFallbackCandidateCache(synthetic, vesselMissing: true));
            Assert.True(ParsekFlight.HasFallbackCandidateCache(predictedStable, vesselMissing: true));
        }

        [Fact]
        public void FinalizeTreeRecordingsAfterFlush_AppliesBackgroundCacheBeforeInference()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var tree = new RecordingTree
            {
                Id = "tree-cache-consumer",
                TreeName = "Cache Consumer Tree",
                ActiveRecordingId = "active-cache-consumer"
            };
            var active = new Recording
            {
                RecordingId = tree.ActiveRecordingId,
                TreeId = tree.Id,
                VesselName = "Active Missing",
                VesselPersistentId = 200,
                ChildBranchPointId = "bp-active",
                ExplicitEndUT = 100.0
            };
            active.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                altitude = 5000.0,
                bodyName = "Kerbin"
            });
            tree.Recordings[active.RecordingId] = active;

            var background = new Recording
            {
                RecordingId = "bg-cache-consumer",
                TreeId = tree.Id,
                VesselName = "Background Cached",
                VesselPersistentId = 100,
                ChildBranchPointId = null,
                ExplicitEndUT = 100.0
            };
            background.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                altitude = 5000.0,
                bodyName = "Kerbin"
            });
            tree.Recordings[background.RecordingId] = background;
            tree.BackgroundMap[background.VesselPersistentId] = background.RecordingId;

            RecordingFinalizationCache cache = MakeDestroyedCache(
                background.RecordingId,
                background.VesselPersistentId,
                terminalUT: 180.0);
            int resolverCalls = 0;

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 120.0,
                isSceneExit: true,
                resolveFinalizationCache: recording =>
                {
                    resolverCalls++;
                    return recording.RecordingId == background.RecordingId
                        ? cache
                        : null;
                });

            Assert.Equal(2, resolverCalls);
            Assert.Equal(TerminalState.Destroyed, background.TerminalStateValue);
            Assert.Equal(180.0, background.ExplicitEndUT);
            Assert.Single(background.OrbitSegments);
            Assert.True(background.OrbitSegments[0].isPredicted);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][FinalizerCache]") &&
                l.Contains("Apply accepted") &&
                l.Contains("consumer=FinalizeIndividualRecording") &&
                l.Contains("Background Cached"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("inferred") && l.Contains("bg-cache-consumer"));
        }

        [Fact]
        public void FinalizeTreeRecordingsAfterFlush_NonSceneActiveCrash_AppliesCacheBeforeDestroyedFallback()
        {
            var tree = new RecordingTree
            {
                Id = "tree-active-crash-cache",
                TreeName = "Active Crash Cache Tree",
                ActiveRecordingId = "active-crash-cache"
            };
            var active = new Recording
            {
                RecordingId = tree.ActiveRecordingId,
                TreeId = tree.Id,
                VesselName = "Active Crash Cached",
                VesselPersistentId = 100,
                ChildBranchPointId = null,
                ExplicitEndUT = 100.0
            };
            active.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                altitude = 5000.0,
                bodyName = "Kerbin"
            });
            tree.Recordings[active.RecordingId] = active;

            RecordingFinalizationCache cache = MakeDestroyedCache(
                active.RecordingId,
                active.VesselPersistentId,
                terminalUT: 150.0);

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 120.0,
                isSceneExit: false,
                resolveFinalizationCache: recording =>
                    recording.RecordingId == active.RecordingId ? cache : null);

            Assert.Equal(TerminalState.Destroyed, active.TerminalStateValue);
            Assert.Equal(150.0, active.ExplicitEndUT);
            Assert.Single(active.OrbitSegments);
            Assert.True(active.OrbitSegments[0].isPredicted);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][FinalizerCache]") &&
                l.Contains("Apply accepted") &&
                l.Contains("consumer=FinalizeIndividualRecording") &&
                l.Contains("Active Crash Cached"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("marking Destroyed") && l.Contains("active-crash-cache"));
        }

        [Fact]
        public void TryHandleDeferredDestructionAbort_FalseDestroyReattachesBackgroundRecorder()
        {
            var docking = new HashSet<uint>();

            ParsekFlight.DeferredDestructionOutcome falseDestroy =
                ParsekFlight.ClassifyDeferredDestruction(
                    vesselPid: 100u,
                    dockingInProgress: docking,
                    vesselStillExists: true);
            Assert.Equal(ParsekFlight.DeferredDestructionOutcome.FalseDestroyReattach, falseDestroy);
            Assert.True(ParsekFlight.ShouldReattachBackgroundRecorderAfterDeferredDestruction(falseDestroy));

            uint reattachedPid = 0;
            var debugLines = new List<string>();
            var infoLines = new List<string>();
            bool handled = ParsekFlight.TryHandleDeferredDestructionAbort(
                vesselPid: 100u,
                outcome: falseDestroy,
                reattachBackgroundRecorder: pid => reattachedPid = pid,
                debugLog: message => debugLines.Add(message),
                infoLog: message => infoLines.Add(message));

            Assert.True(handled);
            Assert.Equal(100u, reattachedPid);
            Assert.Contains(debugLines, l => l.Contains("still exists"));
            Assert.Contains(infoLines, l => l.Contains("reattached background recorder state"));

            docking.Add(100u);
            ParsekFlight.DeferredDestructionOutcome dockingAbort =
                ParsekFlight.ClassifyDeferredDestruction(
                    vesselPid: 100u,
                    dockingInProgress: docking,
                    vesselStillExists: true);
            Assert.Equal(ParsekFlight.DeferredDestructionOutcome.DockingInProgress, dockingAbort);
            Assert.False(ParsekFlight.ShouldReattachBackgroundRecorderAfterDeferredDestruction(dockingAbort));

            reattachedPid = 0;
            handled = ParsekFlight.TryHandleDeferredDestructionAbort(
                vesselPid: 100u,
                outcome: dockingAbort,
                reattachBackgroundRecorder: pid => reattachedPid = pid,
                debugLog: message => debugLines.Add(message),
                infoLog: message => infoLines.Add(message));

            Assert.True(handled);
            Assert.Equal(0u, reattachedPid);

            docking.Clear();
            ParsekFlight.DeferredDestructionOutcome confirmed =
                ParsekFlight.ClassifyDeferredDestruction(
                    vesselPid: 100u,
                    dockingInProgress: docking,
                    vesselStillExists: false);
            Assert.Equal(ParsekFlight.DeferredDestructionOutcome.ConfirmedDestroyed, confirmed);
            Assert.False(ParsekFlight.ShouldReattachBackgroundRecorderAfterDeferredDestruction(confirmed));

            handled = ParsekFlight.TryHandleDeferredDestructionAbort(
                vesselPid: 100u,
                outcome: confirmed,
                reattachBackgroundRecorder: pid => reattachedPid = pid,
                debugLog: message => debugLines.Add(message),
                infoLog: message => infoLines.Add(message));

            Assert.False(handled);
        }

        // ---- a fall to a body without air (todo LEFT-SHIP-CRASH-PREDICTED-LATE) ----

        private const double MunMu = 6.5138398e10;
        private const double MunRadius = 200000.0;
        private const double KerbinMu = 3.5316e12;

        private static Dictionary<string, ExtrapolationBody> MunAndKerbin(double groundAltitude = 0.0)
        {
            TerrainAltitudeResolver ground = (double lat, double lon, out double alt) =>
            {
                alt = groundAltitude;
                return true;
            };
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    GravitationalParameter = MunMu,
                    Radius = MunRadius,
                    SphereOfInfluence = 2429559.1,
                    MaxTerrainAltitude = 7061.0,
                    TerrainBelowDatum = true,
                    MinTerrainAltitude = -250.0,
                    TerrainAltitude = ground
                },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = KerbinMu,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0,
                    SphereOfInfluence = 84159286.0,
                    TerrainAltitude = ground
                }
            };
        }

        /// <summary>
        /// The closed patch stock predicts for a ship at <paramref name="altitude"/> over the Mun
        /// with the given speeds: it starts at the ship and ends one whole period later.
        /// </summary>
        private static OrbitSegment ClosedMunPatch(
            double startUT, double altitude, double horizontalSpeed, double verticalSpeed)
        {
            double r = MunRadius + altitude;
            double h = r * horizontalSpeed;
            double energy = (horizontalSpeed * horizontalSpeed + verticalSpeed * verticalSpeed) / 2.0 - MunMu / r;
            double a = -MunMu / (2.0 * energy);
            double p = h * h / MunMu;
            double e = Math.Sqrt(1.0 - p / a);
            double trueAnomaly = Math.Atan2(verticalSpeed * h / MunMu, p / r - 1.0);
            double ecc = 2.0 * Math.Atan2(
                Math.Sqrt(1.0 - e) * Math.Sin(trueAnomaly / 2.0),
                Math.Sqrt(1.0 + e) * Math.Cos(trueAnomaly / 2.0));
            return new OrbitSegment
            {
                bodyName = "Mun",
                startUT = startUT,
                endUT = startUT + 2.0 * Math.PI * Math.Sqrt(a * a * a / MunMu),
                epoch = startUT,
                semiMajorAxis = a,
                eccentricity = e,
                meanAnomalyAtEpoch = ecc - e * Math.Sin(ecc),
                isPredicted = true
            };
        }

        /// <summary>An inbound flyby of the Mun and the Kerbin patch stock appends behind its exit.</summary>
        private static OrbitSegment[] MunFlybyThenKerbin(double semiMajorAxis, double eccentricity)
        {
            const double exitUT = 10335.0;
            return new[]
            {
                new OrbitSegment
                {
                    bodyName = "Mun", startUT = 0.0, endUT = exitUT, epoch = 0.0,
                    semiMajorAxis = semiMajorAxis, eccentricity = eccentricity,
                    meanAnomalyAtEpoch = -2.2645592, isPredicted = true
                },
                new OrbitSegment
                {
                    bodyName = "Kerbin", startUT = exitUT, endUT = exitUT + 75000.0, epoch = exitUT,
                    semiMajorAxis = 8000000.0, eccentricity = 0.3, meanAnomalyAtEpoch = 1.0, isPredicted = true
                }
            };
        }

        private static IncompleteBallisticFinalizationResult FinalizePatches(
            Dictionary<string, ExtrapolationBody> bodies, params OrbitSegment[] patches)
        {
            var rec = new Recording { RecordingId = "airless-fall", ExplicitEndUT = patches[0].startUT };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.None,
                CapturedPatchCount = patches.Length,
                Segments = patches.ToList()
            };
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec, snapshot, bodies,
                (out BallisticStateVector s) => { s = default(BallisticStateVector); return false; },
                null, out IncompleteBallisticFinalizationResult result));
            return result;
        }

        // catches: the crash of a falling ship dated at the end of stock's closed patch, one whole
        // orbit after the ground (REC4-1).
        [Fact]
        public void AirlessFall_ClosedPatch_EndsAtTheGroundNotOneOrbitLater()
        {
            // 20 km up, 350 m/s across, 60 m/s up: the ground after 313 s, the patch 20 minutes later.
            OrbitSegment fall = ClosedMunPatch(1000.0, 20000.0, 350.0, 60.0);
            Assert.True(fall.endUT > 2000.0);

            IncompleteBallisticFinalizationResult result = FinalizePatches(MunAndKerbin(), fall);

            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.InRange(result.terminalUT, 1300.0, 1330.0);
            Assert.All(result.appendedOrbitSegments, s => Assert.True(s.endUT <= result.terminalUT + 1e-6));
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("clipped re-entering predicted orbit for 'airless-fall' at highest-terrain")
                && l.Contains("body=Mun"));
        }

        // catches: ground below the datum read as the datum, which ends the fall too early (CRW-3).
        [Fact]
        public void AirlessFall_OntoGroundBelowTheDatum_EndsLater()
        {
            OrbitSegment fall = ClosedMunPatch(1000.0, 20000.0, 350.0, 60.0);
            double atDatum = FinalizePatches(MunAndKerbin(), fall).terminalUT;
            IncompleteBallisticFinalizationResult deep = FinalizePatches(MunAndKerbin(-200.0), fall);
            Assert.Equal(TerminalState.Destroyed, deep.terminalState);
            Assert.InRange(deep.terminalUT, atDatum + 0.3, atDatum + 3.0);
        }

        // A fall that starts under the highest peak has no arc above the clip boundary to keep.
        [Fact]
        public void AirlessFall_StartingBelowTheHighestTerrain_EndsAtTheGround()
        {
            IncompleteBallisticFinalizationResult result =
                FinalizePatches(MunAndKerbin(), ClosedMunPatch(1000.0, 3000.0, 300.0, 0.0));
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.InRange(result.terminalUT, 1055.0, 1085.0);
        }

        // catches: a hyperbola into the Mun drawn on past it because the last patch is Kerbin's.
        // The hyperbola is the one the mun-landing-recorded-v4 fixture recorded.
        [Fact]
        public void AirlessFall_HyperbolaFollowedByAnotherBodysPatch_EndsAtTheMun()
        {
            IncompleteBallisticFinalizationResult result =
                FinalizePatches(MunAndKerbin(), MunFlybyThenKerbin(-697372.7, 1.1009256));
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.InRange(result.terminalUT, 4000.0, 5168.0);
            Assert.All(result.appendedOrbitSegments, s => Assert.Equal("Mun", s.bodyName));
        }

        // Mirror: a flyby that clears the highest terrain keeps stock's chain, Kerbin patch included.
        [Fact]
        public void AirlessFlyby_AboveTheHighestTerrain_KeepsStocksPatches()
        {
            IncompleteBallisticFinalizationResult result =
                FinalizePatches(MunAndKerbin(), MunFlybyThenKerbin(-697372.7, 1.32));
            Assert.NotEqual(TerminalState.Destroyed, result.terminalState);
            Assert.Contains(result.appendedOrbitSegments, s => s.bodyName == "Kerbin");
            Assert.DoesNotContain(logLines, l => l.Contains("clipped re-entering"));
        }

        // Mirror: a flyby with its low point between the ground and the highest peak is clipped
        // and handed to the extrapolator, which meets no ground and carries it out of the Mun.
        [Fact]
        public void AirlessFlyby_LowPointUnderTheHighestPeakButOverItsGround_GoesOnToKerbin()
        {
            const double munOrbitRadius = 12000000.0;
            Dictionary<string, ExtrapolationBody> bodies = MunAndKerbin();
            bodies["Mun"].ParentBodyName = "Kerbin";
            bodies["Mun"].ParentFrameState = (double ut, out Vector3d position, out Vector3d velocity) =>
            {
                double rate = Math.Sqrt(KerbinMu / (munOrbitRadius * munOrbitRadius * munOrbitRadius));
                position = new Vector3d(Math.Cos(rate * ut), Math.Sin(rate * ut), 0.0) * munOrbitRadius;
                velocity = new Vector3d(-Math.Sin(rate * ut), Math.Cos(rate * ut), 0.0) * (munOrbitRadius * rate);
            };
            OrbitSegment[] patches = MunFlybyThenKerbin(-697372.7, 1.2911);
            double periapsisAltitude = patches[0].semiMajorAxis * (1.0 - patches[0].eccentricity) - MunRadius;
            Assert.InRange(periapsisAltitude, 2500.0, 3500.0);

            IncompleteBallisticFinalizationResult result = FinalizePatches(bodies, patches);

            Assert.NotEqual(TerminalState.Destroyed, result.terminalState);
            Assert.Contains(logLines, l => l.Contains("clipped re-entering") && l.Contains("body=Mun"));
            Assert.Equal("Kerbin", result.appendedOrbitSegments.Last().bodyName);
            // The Mun leg runs past the low point (UT 5167) to the edge of the Mun's sphere.
            Assert.InRange(result.appendedOrbitSegments.Last().startUT, 10000.0, 11500.0);
        }

        // Mirror: an orbit whose low point is under the highest peaks but over the ground it
        // passes is handed to the extrapolator and does not end in a crash.
        [Fact]
        public void AirlessOrbit_LowPointUnderTheHighestPeakButOverItsGround_IsNotACrash()
        {
            OrbitSegment low = ClosedMunPatch(1000.0, 20000.0, 535.0, 0.0);
            double periapsisAltitude = low.semiMajorAxis * (1.0 - low.eccentricity) - MunRadius;
            Assert.InRange(periapsisAltitude, 500.0, 7000.0);
            Assert.NotEqual(TerminalState.Destroyed, FinalizePatches(MunAndKerbin(), low).terminalState);
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_SuborbitalReentry_ClipsTailAndHandsToBallistic()
        {
            // A re-flown sub-orbital capsule (apoapsis ~98 km, periapsis ~598 km
            // below the surface) is captured by KSP's transition-less patched-conic
            // chain as a CLOSED ellipse that runs underground. The finalizer must
            // clip the predicted tail at the descending atmosphere-entry crossing
            // and hand the start state at that boundary to the ballistic
            // extrapolator, instead of propagating from the underground end of the
            // ellipse (which trips the sub-surface guard and leaves the underground
            // segments on the recording).
            var rec = new Recording
            {
                RecordingId = "scene-exit-reentry-clip",
                ExplicitEndUT = 175.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.None,
                Segments = new List<OrbitSegment>
                {
                    // Two closed-ellipse periods (epoch at apoapsis), both
                    // sub-surface periapsis. Only the above-atmosphere arc of the
                    // first should survive; the rest is underground.
                    new OrbitSegment
                    {
                        bodyName = "Kerbin",
                        startUT = 0.0,
                        endUT = 693.0,
                        semiMajorAxis = 350210.756,
                        eccentricity = 0.99519589,
                        meanAnomalyAtEpoch = Math.PI,
                        epoch = 0.0,
                        isPredicted = true
                    },
                    new OrbitSegment
                    {
                        bodyName = "Kerbin",
                        startUT = 693.0,
                        endUT = 1386.0,
                        semiMajorAxis = 350210.756,
                        eccentricity = 0.99519589,
                        meanAnomalyAtEpoch = Math.PI,
                        epoch = 693.0,
                        isPredicted = true
                    }
                }
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            BallisticStateVector capturedStartState = default(BallisticStateVector);
            bool extrapolated = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = default(BallisticStateVector);
                    return false; // no live fallback; segments must drive the start state
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolated = true;
                    capturedStartState = startState;
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = startState.ut + 60.0,
                        terminalBodyName = "Kerbin",
                        segments = new List<OrbitSegment>()
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.True(extrapolated, "Ballistic extrapolator must run from the clipped atmosphere-entry start state.");

            // The start state handed to the extrapolator is at the atmosphere top,
            // NOT underground.
            double startAltitude = capturedStartState.position.magnitude - 600000.0;
            Assert.InRange(startAltitude, 70000.0 - 100.0, 70000.0 + 100.0);

            // The underground tail is gone: the second period is dropped and the
            // surviving segment is clipped before its (sub-surface) period end.
            Assert.NotNull(result.appendedOrbitSegments);
            Assert.Single(result.appendedOrbitSegments);
            Assert.True(result.appendedOrbitSegments[0].endUT < 693.0,
                "Surviving predicted segment must be clipped at atmosphere entry, not run the full underground period.");
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("clipped re-entering predicted orbit")
                && l.Contains("scene-exit-reentry-clip"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_MissingPatchBody_SkipsLiveOrbitFallback()
        {
            // Regression for the post-merge cache-producer poison: an early-
            // ascent rocket has an incomplete patched-conic chain (a patch
            // with no reference body → MissingPatchBody). The live-orbit
            // fallback for such a vessel returns origin-adjacent coordinates
            // (alt ≈ -body.Radius), which used to trip the sub-surface guard
            // and classify the LIVE rocket as `Destroyed`. The cache producer
            // then cached that Destroyed verdict and poisoned every live
            // recording in its first 30 s of flight. The shared finalizer now
            // bails out when the snapshot failed with anything other than
            // None or NullSolver; only NullSolver is a destroyed-vessel
            // fingerprint.
            var rec = new Recording
            {
                RecordingId = "scene-exit-missing-patch-body",
                ExplicitEndUT = 10.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.MissingPatchBody,
                Segments = new List<OrbitSegment>() // no partial segments
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            bool liveStateSampled = false;
            bool extrapolated = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    liveStateSampled = true;
                    startState = default(BallisticStateVector);
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolated = true;
                    return default(ExtrapolationResult);
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.False(liveStateSampled, "Live-orbit fallback must not run when patched-conic failure indicates transient early-ascent state.");
            Assert.False(extrapolated, "Extrapolator must not run for transient patched-conic failures.");
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("skipping live-orbit fallback")
                && l.Contains("MissingPatchBody"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("patched-conic snapshot failed for 'scene-exit-missing-patch-body'")
                && l.Contains("with MissingPatchBody"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_StillRunsLiveOrbitFallback()
        {
            // The NullSolver fingerprint means KSP has torn down the vessel's
            // orbit solver, which only happens for destroyed vessels. The
            // shared finalizer must still fall back to the live-orbit path in
            // this case so the sub-surface guard can classify the recording
            // as Destroyed.
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver",
                ExplicitEndUT = 500.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            bool liveStateSampled = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    liveStateSampled = true;
                    // Mirror the destroyed-vessel fingerprint: position collapsed to origin.
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(5.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false),
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.True(liveStateSampled);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
        }

        // ==================================================================
        // SITE-2 FRAME FIX (calibration run 2026-08-04_2142): the destroyed-vessel
        // verdict must survive the seed correction.
        //
        // The old seed read an ABSOLUTE Y-up world position, which under KSP's
        // vessel-centred floating origin collapsed to |r| ~ 0 and manufactured
        // alt ~ -Radius - so EVERY no-solver fallback reached SubSurfaceStart. With
        // the seed in the extrapolator's own frame a live orbit that still has usable
        // elements no longer trips that guard, and without a compensating
        // classification ParsekFlight's DetermineTerminalState(v.situation, v)
        // fallback would silently rewrite the Destroyed verdict as SUB_ORBITAL.
        // ==================================================================

        /// <summary>
        /// The regression cell for the compensating classification: a NullSolver snapshot
        /// whose live-orbit fallback now yields a perfectly HEALTHY state still classifies
        /// Destroyed, via <see cref="ExtrapolationFailureReason.NoSolverStart"/>, and still
        /// force-applies with no segments. The stubbed extrapolation deliberately SUCCEEDS
        /// (Orbiting, one segment) so the cell proves the no-solver route wins over a
        /// genuine forward prediction rather than merely filling a gap where none existed.
        /// </summary>
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_HealthyLiveOrbitStillClassifiesDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-healthy-live-orbit",
                ExplicitStartUT = 400.0,
                ExplicitEndUT = 500.0
            };

            bool extrapolated = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    // 100 km circular: exactly what the FIXED site-2 seed produces for a
                    // vessel KSP has torn the solver off. Nothing sub-surface about it.
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(700000.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 2246.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolated = true;
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = startState.ut + 100000.0,
                        terminalBodyName = startState.bodyName,
                        terminalPosition = startState.position,
                        terminalVelocity = startState.velocity,
                        segments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = startState.ut,
                                endUT = startState.ut + 100000.0,
                                semiMajorAxis = 700000.0,
                                eccentricity = 0.0,
                                epoch = startState.ut
                            }
                        },
                        failureReason = ExtrapolationFailureReason.None
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(extrapolated);
            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.NoSolverStart, result.extrapolationFailureReason);
            // Pre-fix shape preserved: terminal at the fallback's own UT, predicted tail
            // discarded, nothing appended to the recording.
            Assert.Equal(500.0, result.terminalUT);
            Assert.Null(result.appendedOrbitSegments);
            Assert.Equal(0, result.extrapolatedSegmentCount);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("no-solver live-orbit fallback")
                && l.Contains("scene-exit-null-solver-healthy-live-orbit")
                && l.Contains("snapshotFailure=NullSolver")
                && l.Contains("startAlt=100000.0"));
        }

        /// <summary>
        /// The other half of the same guarantee: the no-solver route is offered to the SAME
        /// recorded-point suppression the sub-surface route has always had, so the
        /// populations that route was written for (EVA children, decoupled debris whose
        /// recording still carries a fresh above-ground body-fixed sample) keep their
        /// protection after the frame fix instead of being newly declared Destroyed.
        /// </summary>
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_HealthyLiveOrbitDestroyedIsStillSuppressedByAFreshRecordedPoint()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-healthy-suppressed",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });

            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(700000.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 2246.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) => new ExtrapolationResult
                {
                    terminalState = TerminalState.Orbiting,
                    terminalUT = startState.ut,
                    terminalBodyName = startState.bodyName,
                    terminalPosition = startState.position,
                    terminalVelocity = startState.velocity,
                    segments = new List<OrbitSegment>(),
                    failureReason = ExtrapolationFailureReason.None
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.NoSolverStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-healthy-suppressed"));
        }

        /// <summary>
        /// Anti-over-reach: the no-solver route is the LIVE-ORBIT FALLBACK's fingerprint. A
        /// NullSolver snapshot that nonetheless captured a predicted tail propagates from
        /// that tail, never touches the fallback, and must keep the extrapolation's own
        /// verdict.
        /// </summary>
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_WithPredictedTail_KeepsTheExtrapolatedVerdict()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-with-tail",
                ExplicitStartUT = 400.0,
                ExplicitEndUT = 500.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Kerbin",
                        startUT = 500.0,
                        endUT = 600.0,
                        semiMajorAxis = 700000.0,
                        eccentricity = 0.0,
                        epoch = 500.0,
                        isPredicted = true
                    }
                }
            };

            bool liveStateSampled = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    liveStateSampled = true;
                    startState = default(BallisticStateVector);
                    return false;
                },
                (startState, extrapolationBodies) => new ExtrapolationResult
                {
                    terminalState = TerminalState.Orbiting,
                    terminalUT = 900.0,
                    terminalBodyName = "Kerbin",
                    terminalPosition = startState.position,
                    terminalVelocity = startState.velocity,
                    segments = new List<OrbitSegment>(),
                    failureReason = ExtrapolationFailureReason.None
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.False(liveStateSampled);
            Assert.Equal(TerminalState.Orbiting, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.None, result.extrapolationFailureReason);
        }

        [Theory]
        // usedLiveOrbitFallback, snapshot failure, extrapolation failure, expected
        [InlineData(true, (int)PatchedConicSnapshotFailureReason.NullSolver, (int)ExtrapolationFailureReason.None, true)]
        [InlineData(true, (int)PatchedConicSnapshotFailureReason.NullSolver, (int)ExtrapolationFailureReason.DegenerateStateVector, true)]
        // The extrapolator's own sub-surface guard still owns the genuinely collapsed case.
        [InlineData(true, (int)PatchedConicSnapshotFailureReason.NullSolver, (int)ExtrapolationFailureReason.SubSurfaceStart, false)]
        // Propagated from a predicted tail, not from the live orbit.
        [InlineData(false, (int)PatchedConicSnapshotFailureReason.NullSolver, (int)ExtrapolationFailureReason.None, false)]
        // A healthy snapshot that simply produced no patches is not a destroyed vessel.
        [InlineData(true, (int)PatchedConicSnapshotFailureReason.None, (int)ExtrapolationFailureReason.None, false)]
        public void IsNoSolverDestroyedFallback_RequiresTheLiveFallbackAndANullSolverSnapshot(
            bool usedLiveOrbitFallback,
            int snapshotFailureReason,
            int extrapolationFailureReason,
            bool expected)
        {
            Assert.Equal(
                expected,
                IncompleteBallisticSceneExitFinalizer.IsNoSolverDestroyedFallback(
                    (PatchedConicSnapshotFailureReason)snapshotFailureReason,
                    usedLiveOrbitFallback,
                    (ExtrapolationFailureReason)extrapolationFailureReason));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_FreshRecordedPointSuppressesSubSurfaceDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-fresh-recorded-point",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            bool liveStateSampled = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    liveStateSampled = true;
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(5.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false),
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.True(liveStateSampled);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-fresh-recorded-point")
                && l.Contains("recordingStartUT=500.000")
                && l.Contains("recordedBody=Kerbin")
                && l.Contains("liveBody=Kerbin")
                && l.Contains("recordedAlt=")
                && l.Contains("liveAlt="));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("scene-exit-null-solver-fresh-recorded-point"));
            // Recovery declines on a zero-velocity recorded point; the
            // existing suppression path must still fire.
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("recorded-point recovery declined")
                && l.Contains("scene-exit-null-solver-fresh-recorded-point")
                && l.Contains("reason=velocity-zero"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RecordedPointWithVelocityRecoversThroughExtrapolation()
        {
            // Playtest regression (Kerbal X upper stage + 6 SRBs at scene
            // exit): vessel's orbit solver was torn down → PatchedConicSnapshot
            // fails with NullSolver, the live-orbit fallback samples
            // origin-collapsed coords (alt≈-Radius), the sub-surface guard
            // fires SubSurfaceStart, the suppression detects a fresh
            // above-ground recorded point and (previously) just bailed —
            // leaving the recording at its instantaneous SubOrbital terminal
            // even though the predicted orbit dives well below atmosphere.
            //
            // The recovery path now reseeds an orbit from the recorded point's
            // recorded velocity and re-runs the extrapolator from that body-
            // relative state; on a non-sub-surface result the recording is
            // reclassified to whatever the real impact produces (typically
            // Destroyed for sub-orbital ballistic tails).
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-recovery",
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87,
                velocity = new Vector3(2200.0f, 0.0f, 0.0f)
            });
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = KerbinBodies();

            // Inject the recovery start state directly so the recovery branch
            // does not depend on FlightGlobals / KSP's Orbit math in xUnit.
            // The injected state mirrors what the real OrbitReseed-based
            // builder would produce: body-relative position above atmosphere,
            // recorded inertial velocity carried through unchanged.
            var recoveryStartState = new BallisticStateVector
            {
                ut = 500.0,
                bodyName = "Kerbin",
                position = new Vector3d(670000.0, 0.0, 0.0),
                velocity = new Vector3d(0.0, 2200.0, 0.0),
                orbitalFrameRotation = Quaternion.identity
            };
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) => point.ut == 500.0 ? recoveryStartState : (BallisticStateVector?)null;

            BallisticStateVector? capturedRecoveryStartState = null;
            int extrapolateCallCount = 0;
            var impactSegment = new OrbitSegment
            {
                startUT = 500.0,
                endUT = 720.0,
                bodyName = "Kerbin",
                inclination = 0.5,
                eccentricity = 0.85,
                semiMajorAxis = 410000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 3.0,
                epoch = 500.0,
                isPredicted = true
            };

            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    if (extrapolateCallCount == 1)
                    {
                        // First call: live-orbit fallback. Return the
                        // observed sub-surface verdict the recovery is meant
                        // to replace.
                        return BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false);
                    }

                    // Second call: recovery start state derived from the
                    // recorded point. Return a clean Destroyed-at-impact
                    // result so the test asserts the reclassification.
                    capturedRecoveryStartState = startState;
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 720.0,
                        terminalBodyName = "Kerbin",
                        terminalPosition = new Vector3d(600000.0, 0.0, 0.0),
                        terminalVelocity = new Vector3d(0.0, 0.0, 0.0),
                        segments = new List<OrbitSegment> { impactSegment },
                        failureReason = ExtrapolationFailureReason.None
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(2, extrapolateCallCount);
            Assert.True(capturedRecoveryStartState.HasValue);
            Assert.Equal(500.0, capturedRecoveryStartState.Value.ut);
            Assert.Equal("Kerbin", capturedRecoveryStartState.Value.bodyName);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(720.0, result.terminalUT, 1);
            Assert.NotEqual(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Null(result.subSurfaceDestroyedBodyName);
            Assert.NotNull(result.appendedOrbitSegments);
            Assert.Single(result.appendedOrbitSegments);
            Assert.Equal(720.0, result.appendedOrbitSegments[0].endUT, 1);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][Extrapolator]")
                && l.Contains("recovered sub-surface live-orbit fallback")
                && l.Contains("scene-exit-null-solver-recovery")
                && l.Contains("pointUT=500.000"));
            // The old suppression WARN must not fire when recovery succeeds.
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-recovery"));
        }

        // RF-L2 `2026-10-22_1026`: the first finalizer pass on a just-decoupled booster ran
        // before its seed section closed, so the recording had no TrackSections and its one
        // flat point was the Relative seed (anchor-local dx/dy/dz = 0 / -0.46 / 0, read as
        // altitude 0.0 while the booster was 305 m up). The recovery reseeded an orbit from
        // that point and shipped Orbiting. The flat list must not be read as body-fixed for a
        // parent-anchored recording, so no recovery runs and the live-orbit verdict stands.
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_ParentAnchoredFlatRelativeSeed_NotReadAsSurfacePoint()
        {
            var rec = new Recording
            {
                RecordingId = "parent-anchored-open-seed",
                ParentAnchorRecordingId = "parent-rec",
                IsDebris = false,
                ExplicitStartUT = 31.12,
                ExplicitEndUT = 31.12
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 31.12,
                bodyName = "Kerbin",
                latitude = 0.0,
                longitude = -0.455,
                altitude = 0.0,
                velocity = new Vector3(-76.37f, -0.17f, 51.99f)
            });
            bool recoveryBuilderCalled = false;
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) =>
                {
                    recoveryBuilderCalled = true;
                    return null;
                };

            int extrapolateCallCount = 0;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    return BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false);
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(1, extrapolateCallCount);
            Assert.False(recoveryBuilderCalled);
            Assert.NotEqual(TerminalState.Orbiting, result.terminalState);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("recovered sub-surface live-orbit fallback")
                && l.Contains("parent-anchored-open-seed"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Sub-surface contradiction accepted")
                && l.Contains("parent-anchored-open-seed"));
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("refused flat Points for parent-anchored recording")
                && l.Contains("rec=parent-anchored-open-seed")
                && l.Contains("reader=surface-point-search"));
        }

        private static Recording MakeChuteDescentRecording(string recordingId, params PartEvent[] events)
        {
            var rec = new Recording
            {
                RecordingId = recordingId,
                ExplicitStartUT = 470.0,
                ExplicitEndUT = 500.0
            };
            // A booster hanging under its canopy about 330 m up when the player leaves flight.
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.1,
                longitude = -74.5,
                altitude = 331.7,
                velocity = new Vector3(0.0f, -6.0f, 0.0f)
            });
            rec.PartEvents.AddRange(events);
            return rec;
        }

        private static PartEvent ChuteEvent(double ut, PartEventType type, uint pid = 4242u)
        {
            return new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = type,
                partName = "parachuteSingle"
            };
        }

        private bool TryFinalizeNullSolverChuteDescent(
            Recording rec,
            out int recoveryAttempts,
            out IncompleteBallisticFinalizationResult result)
        {
            int attempts = 0;
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) =>
                {
                    attempts++;
                    return new BallisticStateVector
                    {
                        ut = point.ut,
                        bodyName = "Kerbin",
                        position = new Vector3d(600331.7, 0.0, 0.0),
                        velocity = new Vector3d(-6.0, 174.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            int extrapolateCallCount = 0;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    if (extrapolateCallCount == 1)
                    {
                        return BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false);
                    }
                    // A drag-free fall from 330 m: the ballistic answer is an impact.
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 507.2,
                        terminalBodyName = "Kerbin",
                        terminalPosition = new Vector3d(600000.0, 0.0, 0.0),
                        terminalVelocity = new Vector3d(0.0, 0.0, 0.0),
                        segments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                startUT = 500.0,
                                endUT = 507.2,
                                bodyName = "Kerbin",
                                eccentricity = 0.99,
                                semiMajorAxis = 300000.0,
                                epoch = 500.0,
                                isPredicted = true
                            }
                        },
                        failureReason = ExtrapolationFailureReason.None
                    };
                },
                out result);
            recoveryAttempts = attempts;
            return built;
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_OpenParachuteSkipsRecoveryAndKeepsSuppression()
        {
            // SCENE-EXIT-FINALIZER-CRASHES-A-CHUTE-DESCENT (RF-L2): leaving flight while a
            // booster hangs under its chute must not extrapolate a drag-free fall into a
            // crash; the suppression keeps the recorder's SubOrbital verdict.
            Recording rec = MakeChuteDescentRecording(
                "scene-exit-null-solver-open-chute",
                ChuteEvent(480.0, PartEventType.ParachuteSemiDeployed),
                ChuteEvent(482.0, PartEventType.ParachuteDeployed));

            bool built = TryFinalizeNullSolverChuteDescent(
                rec, out int recoveryAttempts, out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(0, recoveryAttempts);
            Assert.Null(result.appendedOrbitSegments);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("recorded-point recovery declined")
                && l.Contains("scene-exit-null-solver-open-chute")
                && l.Contains("reason=open-parachute pid=4242"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-open-chute"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("recovered sub-surface live-orbit fallback")
                && l.Contains("scene-exit-null-solver-open-chute"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_CutParachuteStillRecovers()
        {
            // The mirror: a chute cut before the recorded point no longer slows the fall,
            // so the recovery still extrapolates it and the impact stands.
            Recording rec = MakeChuteDescentRecording(
                "scene-exit-null-solver-cut-chute",
                ChuteEvent(480.0, PartEventType.ParachuteDeployed),
                ChuteEvent(485.0, PartEventType.ParachuteCut));

            bool built = TryFinalizeNullSolverChuteDescent(
                rec, out int recoveryAttempts, out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(1, recoveryAttempts);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Contains(logLines, l =>
                l.Contains("recovered sub-surface live-orbit fallback")
                && l.Contains("scene-exit-null-solver-cut-chute"));
        }

        [Fact]
        public void TryFindOpenParachuteAtUT_ReadsTheLatestStatePerPartAtOrBeforeTheUT()
        {
            Recording rec = new Recording { RecordingId = "chute-state" };
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 100.0, out _));

            // Deployed after the UT: not open yet.
            rec.PartEvents.Add(ChuteEvent(120.0, PartEventType.ParachuteDeployed, 1u));
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 100.0, out _));
            // Deployed exactly at the UT counts.
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 120.0, out uint pid));
            Assert.Equal(1u, pid);

            // Destroyed chute part: closed.
            rec.PartEvents.Add(ChuteEvent(125.0, PartEventType.ParachuteDestroyed, 1u));
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 130.0, out _));

            // A second chute still open; an out-of-order earlier event does not override it.
            rec.PartEvents.Add(ChuteEvent(126.0, PartEventType.ParachuteSemiDeployed, 2u));
            rec.PartEvents.Add(ChuteEvent(90.0, PartEventType.ParachuteCut, 2u));
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 130.0, out pid));
            Assert.Equal(2u, pid);

            // Repacked (EVA) and whole-part destruction close it too.
            rec.PartEvents.Add(ChuteEvent(127.0, PartEventType.ParachuteRepacked, 2u));
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 130.0, out _));
            rec.PartEvents.Add(ChuteEvent(128.0, PartEventType.ParachuteDeployed, 3u));
            rec.PartEvents.Add(ChuteEvent(129.0, PartEventType.Destroyed, 3u));
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 130.0, out _));

            // A chute that came off as the root of a departing piece no longer counts.
            rec.PartEvents.Add(ChuteEvent(140.0, PartEventType.ParachuteDeployed, 7u));
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 140.5, out pid));
            Assert.Equal(7u, pid);
            rec.PartEvents.Add(ChuteEvent(141.0, PartEventType.Decoupled, 7u));
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 150.0, out _));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RecordedPointRecoveryAlsoSubSurfaceFallsThroughToSuppression()
        {
            // Defensive: if the recorded point's velocity still extrapolates
            // sub-surface (pathological state vector — e.g. recorded velocity
            // pointing straight into the planet from a recorded sample whose
            // altitude was just barely above the threshold), recovery refuses
            // to commit and the original suppression must still fire.
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-recovery-still-sub-surface",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87,
                velocity = new Vector3(2200.0f, 0.0f, 0.0f)
            });
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = KerbinBodies();

            // Override returns a "recovery" state that also collapses to the
            // body origin — drives the second extrapolate call back into
            // SubSurfaceStart.
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) => new BallisticStateVector
                {
                    ut = point.ut,
                    bodyName = point.bodyName,
                    position = new Vector3d(5.0, 0.0, 0.0),
                    velocity = new Vector3d(0.0, 0.0, 0.0),
                    orbitalFrameRotation = Quaternion.identity
                };

            int extrapolateCallCount = 0;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    return BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false);
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(2, extrapolateCallCount);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("recorded-point recovery for")
                && l.Contains("also produced SubSurfaceStart"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-recovery-still-sub-surface"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildParentStructuralPointSkipsRecovery()
        {
            // Defensive: when the suppression branch falls through to
            // `TryFindParentEvaStructuralSurfacePoint`, the recorded point
            // carries the PARENT vessel's velocity at EVA-UT, not the EVA
            // child's post-separation jetpack/inertial trajectory. Reseeding
            // from it would commit a wrong terminal on the child. Recovery
            // must decline + the original suppression must still fire, even
            // when the structural point itself has a non-zero velocity.
            Recording parent = MakeTreeRecording("eva-parent-with-velocity");
            parent.Points.Add(FlightRecorder.ApplyStructuralEventFlag(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 65.0,
                velocity = new Vector3(2200.0f, 0.0f, 0.0f)
            }));
            Recording sibling = MakeTreeRecording("eva-sibling-with-velocity");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-child-parent-structural-velocity",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-with-velocity");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-with-velocity");

            // The recovery override must never run for this case — assert
            // by tripping the test if it fires.
            int recoveryAttempts = 0;
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (_, __) =>
                {
                    recoveryAttempts++;
                    return null;
                };

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(0, recoveryAttempts);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("recorded-point recovery declined")
                && l.Contains("eva-child-parent-structural-velocity")
                && l.Contains("reason=parent-structural-eva-source"));
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-child-parent-structural-velocity")
                && l.Contains("source=parent-structural-eva:eva-parent-with-velocity:Points"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RecoveryBuilderDeclinedFallsThroughToSuppression()
        {
            // Defensive: when the recovery builder explicitly declines (e.g.
            // body unresolved, velocity zero, OrbitReseed failure) the
            // original suppression must still fire, with a verbose breadcrumb
            // recording the decline reason.
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-recovery-builder-declined",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87,
                velocity = new Vector3(2200.0f, 0.0f, 0.0f)
            });
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = KerbinBodies();

            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (_, __) => null;

            int extrapolateCallCount = 0;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    return BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false);
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(1, extrapolateCallCount);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("recorded-point recovery declined")
                && l.Contains("reason=override-declined"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]")
                && l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-recovery-builder-declined"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildUsesParentStructuralPoint()
        {
            Recording parent = MakeParentRecordingWithStructuralPoint(
                recordingId: "eva-parent",
                pointUT: 499.75,
                altitude: 65.0);
            Recording sibling = MakeTreeRecording("eva-sibling");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-child",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-child")
                && l.Contains("source=parent-structural-eva:eva-parent:Points")
                && l.Contains("pointUT=499.750"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("eva-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildParentStructuralPointOutsideWindowStillDestroys()
        {
            Recording parent = MakeParentRecordingWithStructuralPoint(
                recordingId: "eva-stale-parent",
                pointUT: 499.0,
                altitude: 65.0);
            Recording sibling = MakeTreeRecording("eva-stale-sibling");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-stale-child",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-stale");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-stale");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-stale-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildStaleChildPointFallsBackToParentStructuralPoint()
        {
            Recording parent = MakeParentRecordingWithStructuralPoint(
                recordingId: "eva-parent-near-child-stale",
                pointUT: 500.0,
                altitude: 65.0);
            Recording sibling = MakeTreeRecording("eva-sibling-near-child-stale");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-child-stale-point",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-child-stale-point");
            evaChild.Points.Add(new TrajectoryPoint
            {
                ut = 499.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 65.0
            });
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-child-stale-point");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-child-stale-point")
                && l.Contains("source=parent-structural-eva:eva-parent-near-child-stale:Points")
                && l.Contains("pointUT=500.000"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("eva-child-stale-point"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_NonEvaChildParentStructuralPointStillDestroys()
        {
            Recording parent = MakeParentRecordingWithStructuralPoint(
                recordingId: "non-eva-parent",
                pointUT: 500.0,
                altitude: 65.0);
            Recording sibling = MakeTreeRecording("non-eva-sibling");
            Recording child = MakeTreeRecording("non-eva-child");
            child.ParentRecordingId = sibling.RecordingId;
            child.ParentBranchPointId = "bp-non-eva";
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, child, "bp-non-eva");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                child,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("non-eva-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildParentNonFiniteStructuralPointStillDestroys()
        {
            Recording parent = MakeTreeRecording("eva-nonfinite-parent");
            parent.Points.Add(FlightRecorder.ApplyStructuralEventFlag(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = double.NaN,
                longitude = -70.02,
                altitude = 65.0
            }));
            Recording sibling = MakeTreeRecording("eva-nonfinite-sibling");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-nonfinite-child",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-nonfinite");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-nonfinite");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-nonfinite-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_EvaChildParentRelativeBodyFixedStructuralPointSuppressesDestroyed()
        {
            Recording parent = MakeTreeRecording("eva-relative-parent");
            parent.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 499.9,
                endUT = 500.0,
                frames = new List<TrajectoryPoint>
                {
                    FlightRecorder.ApplyStructuralEventFlag(new TrajectoryPoint
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        latitude = 1234.0,
                        longitude = 5678.0,
                        altitude = -999.0
                    })
                },
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    FlightRecorder.ApplyStructuralEventFlag(new TrajectoryPoint
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        latitude = -0.11,
                        longitude = -70.02,
                        altitude = 65.0
                    })
                }
            });
            Recording sibling = MakeTreeRecording("eva-relative-sibling");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-relative-child",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-relative");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-relative");

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-relative-child")
                && l.Contains("source=parent-structural-eva:eva-relative-parent:TrackSection[0].bodyFixedFrames"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SuppressedEvaSubSurface_FinalizesLandedWithSnapshot()
        {
            Recording parent = MakeParentRecordingWithStructuralPoint(
                recordingId: "eva-positive-parent",
                pointUT: 500.0,
                altitude: 65.0);
            Recording sibling = MakeTreeRecording("eva-positive-sibling");
            Recording evaChild = MakeEvaChildRecording(
                recordingId: "eva-positive-child",
                siblingRecordingId: sibling.RecordingId,
                parentBranchPointId: "bp-eva-positive");
            evaChild.VesselPersistentId = 4242u;
            evaChild.VesselSnapshot = MakeSnapshotWithPart("LANDED");
            evaChild.GhostVisualSnapshot = MakeSnapshotWithPart("LANDED");
            RecordingTree tree = MakeEvaBranchTree(parent, sibling, evaChild, "bp-eva-positive");

            bool suppressed = TryFinalizeNullSolverWithSubSurfaceLiveState(
                evaChild,
                tree,
                out IncompleteBallisticFinalizationResult suppressionResult);

            Assert.False(suppressed);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, suppressionResult.extrapolationFailureReason);
            Assert.False(evaChild.TerminalStateValue.HasValue);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("eva-positive-child")
                && l.Contains("source=parent-structural-eva:eva-positive-parent:Points"));

            var surfacePoint = new TrajectoryPoint
            {
                ut = 500.02,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 65.0
            };
            evaChild.Points.Add(surfacePoint);
            evaChild.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 500.0,
                endUT = 500.02,
                environment = SegmentEnvironment.SurfaceStationary,
                frames = new List<TrajectoryPoint> { surfacePoint }
            });

            bool suppliedSnapshot = ParsekFlight.FinalizeIndividualRecording(
                evaChild,
                commitUT: 500.05,
                isSceneExit: true,
                treeContext: tree,
                findVesselByPid: _ => null,
                liveVesselAccess: new ParsekFlight.FinalizationLiveVesselAccess(isFound: _ => false));

            Assert.False(suppliedSnapshot);
            Assert.Equal(TerminalState.Landed, evaChild.TerminalStateValue);
            Assert.True(evaChild.TerminalPosition.HasValue);
            Assert.Equal(SurfaceSituation.Landed, evaChild.TerminalPosition.Value.situation);
            Assert.NotNull(evaChild.VesselSnapshot);
            Assert.NotNull(evaChild.GhostVisualSnapshot);
            Assert.Equal(1, CountPartNodes(evaChild.VesselSnapshot));
            Assert.Equal(1, CountPartNodes(evaChild.GhostVisualSnapshot));
            Assert.Contains(logLines, l =>
                l.Contains("not found on scene exit for recording 'eva-positive-child'")
                && l.Contains("inferred Landed from trajectory"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("eva-positive-child"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("marking Destroyed")
                && l.Contains("eva-positive-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_SuppressionWarnsPerRecording()
        {
            var first = new Recording
            {
                RecordingId = "scene-exit-null-solver-per-recording-log-a",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            first.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });
            var second = new Recording
            {
                RecordingId = "scene-exit-null-solver-per-recording-log-b",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            second.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });

            bool firstBuilt = TryFinalizeNullSolverWithSubSurfaceLiveState(
                first,
                out IncompleteBallisticFinalizationResult firstResult);
            bool secondBuilt = TryFinalizeNullSolverWithSubSurfaceLiveState(
                second,
                out IncompleteBallisticFinalizationResult secondResult);

            Assert.False(firstBuilt);
            Assert.False(secondBuilt);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, firstResult.extrapolationFailureReason);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, secondResult.extrapolationFailureReason);
            Assert.Equal(1, CountLogLines(
                "suppressing sub-surface Destroyed",
                "scene-exit-null-solver-per-recording-log-a"));
            Assert.Equal(1, CountLogLines(
                "suppressing sub-surface Destroyed",
                "scene-exit-null-solver-per-recording-log-b"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_StaleRecordedPointStillClassifiesDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-stale-recorded-point",
                ExplicitStartUT = 490.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 490.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(5.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false),
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-stale-recorded-point"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RelativeFlatPointDoesNotSuppressSubSurfaceDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-relative-flat-point",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            var relativePoint = new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = 0.0,
                longitude = 0.0,
                altitude = 10.0
            };
            rec.Points.Add(relativePoint);
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.SurfaceMobile,
                startUT = 500.0,
                endUT = 500.0,
                frames = new List<TrajectoryPoint> { relativePoint },
                bodyFixedFrames = new List<TrajectoryPoint>()
            });

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(rec, out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-relative-flat-point"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RelativebodyFixedFrameCanSuppressSubSurfaceDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-relative-absolute-frame",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            var relativePoint = new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = 0.0,
                longitude = 0.0,
                altitude = 10.0
            };
            var absolutePoint = new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            };
            rec.Points.Add(relativePoint);
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.SurfaceMobile,
                startUT = 500.0,
                endUT = 500.0,
                frames = new List<TrajectoryPoint> { relativePoint },
                bodyFixedFrames = new List<TrajectoryPoint> { absolutePoint }
            });

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(rec, out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-relative-absolute-frame")
                && l.Contains("source=TrackSection[0].bodyFixedFrames"));
        }

        // ---------------------------------------------------------------
        // Parent-anchored Relative-frame sub-surface mechanism fix:
        // a parent-anchored debris/child recording's live vessel orbit is the
        // origin-collapse NullSolver fingerprint (alt ~= -bodyRadius). Its
        // authored body-fixed surface (Relative TrackSection.bodyFixedFrames) is
        // authoritative even when the only authored body-fixed sample sits just
        // outside the tight 0.5s "fresh split" window, which is keyed off the
        // (bogus) live-orbit UT.
        // ---------------------------------------------------------------

        [Fact]
        public void IsRecordedSurfaceContradictionAccepted_NonParentAnchored_RequiresFreshSplitWindow()
        {
            // Non-parent-anchored: the live-orbit UT is meaningful, so only the
            // tight fresh-split window admits the contradiction.
            var rec = new Recording
            {
                RecordingId = "non-anchored",
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 110.0
            };
            var recordedPoint = new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 900.0 };
            var startState = new BallisticStateVector { ut = 100.7, bodyName = "Kerbin" };
            var result = new IncompleteBallisticFinalizationResult { subSurfaceDestroyedAltitude = -599034.0 };

            // deltaUT = 0.7 > 0.5 and not parent-anchored -> rejected.
            Assert.False(IncompleteBallisticSceneExitFinalizer.IsRecordedSurfaceContradictionAccepted(
                rec, recordedPoint, 0.7, "TrackSection[0].bodyFixedFrames", startState, result));

            // deltaUT = 0.4 <= 0.5 -> accepted (fresh-split coincidence).
            Assert.True(IncompleteBallisticSceneExitFinalizer.IsRecordedSurfaceContradictionAccepted(
                rec, recordedPoint, 0.4, "TrackSection[0].bodyFixedFrames", startState, result));
        }

        [Fact]
        public void IsRecordedSurfaceContradictionAccepted_ParentAnchored_AcceptsBodyFixedPointOutsideFreshSplitWindow()
        {
            // Parent-anchored: live-orbit UT is bogus, so the body-fixed surface is
            // authoritative as long as the recorded point lies within the recording's
            // own authored coverage (start - slack .. end + slack), even though
            // deltaUT (vs the bogus live-orbit UT) exceeds the fresh-split window.
            var rec = new Recording
            {
                RecordingId = "anchored-debris",
                ParentAnchorRecordingId = "parent-rec",
                IsDebris = true,
                ExplicitStartUT = 21.2,
                ExplicitEndUT = 27.8
            };
            // This mirrors the playtest: the only authored body-fixed seed point
            // is at ut=21.2; the live-orbit fallback UT is the commit UT 21.72, so
            // deltaUT = 0.52 (just outside the 0.5s window).
            var recordedPoint = new TrajectoryPoint { ut = 21.2, bodyName = "Kerbin", altitude = 961.97 };
            var startState = new BallisticStateVector { ut = 21.72, bodyName = "Kerbin" };
            var result = new IncompleteBallisticFinalizationResult { subSurfaceDestroyedAltitude = -599034.5 };

            Assert.True(IncompleteBallisticSceneExitFinalizer.IsRecordedSurfaceContradictionAccepted(
                rec, recordedPoint, 0.52, "TrackSection[0].bodyFixedFrames", startState, result));
            Assert.Contains(logLines, l =>
                l.Contains("[Extrapolator]")
                && l.Contains("Sub-surface contradiction accepted via parent-anchored body-fixed surface")
                && l.Contains("rec=anchored-debris")
                && l.Contains("recordedAlt=962.0")
                && l.Contains("liveAlt=-599034.5"));
        }

        [Fact]
        public void IsRecordedSurfaceContradictionAccepted_ParentAnchored_RejectsPointFarOutsideAuthoredCoverage()
        {
            // A recorded point far outside the recording's authored coverage (even
            // for a parent-anchored recording) must not be accepted: that would be a
            // pathological cross-recording contamination, not the recording's own
            // body-fixed surface.
            var rec = new Recording
            {
                RecordingId = "anchored-debris-2",
                ParentAnchorRecordingId = "parent-rec",
                IsDebris = true,
                ExplicitStartUT = 21.2,
                ExplicitEndUT = 27.8
            };
            var recordedPoint = new TrajectoryPoint { ut = 999.0, bodyName = "Kerbin", altitude = 961.97 };
            var startState = new BallisticStateVector { ut = 21.72, bodyName = "Kerbin" };
            var result = new IncompleteBallisticFinalizationResult { subSurfaceDestroyedAltitude = -599034.5 };

            // ut=999 is well beyond endUT(27.8)+slack(5) -> rejected.
            Assert.False(IncompleteBallisticSceneExitFinalizer.IsRecordedSurfaceContradictionAccepted(
                rec, recordedPoint, 977.28, "TrackSection[0].bodyFixedFrames", startState, result));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_ParentAnchoredRelativeDebris_ReseedsFromBodyFixedSurface_NotBogusLiveAltitude()
        {
            // End-to-end mechanism check (scenario (a) + (b)): a parent-anchored
            // debris recording whose only authored body-fixed sample is the seed at
            // deltaUT=0.52s (outside the fresh-split window). The live-orbit fallback
            // collapses to the body origin (alt ~= -599034). The fix accepts the
            // body-fixed surface as authoritative and reseeds the extrapolation from
            // its real lat/lon/alt + recorded (downward) velocity, producing a
            // genuine terrain impact -> still Destroyed, but for the RIGHT reason
            // (real body-fixed terminal), NOT the bogus -599034 origin-collapse.
            var rec = new Recording
            {
                RecordingId = "parent-anchored-debris-bodyfixed",
                ParentAnchorRecordingId = "parent-rec",
                IsDebris = true,
                ExplicitStartUT = 21.2,
                ExplicitEndUT = 27.8
            };
            // Body-fixed seed: genuinely above ground (961.97 m), at ut=21.2.
            var bodyFixedSeed = new TrajectoryPoint
            {
                ut = 21.2,
                bodyName = "Kerbin",
                latitude = -0.0976,
                longitude = -74.5449,
                altitude = 961.97,
                velocity = new Vector3(-122.9f, -1.04f, 47.83f)
            };
            // Anchor-local metre offsets in frames (the misleading lat/lon/alt the
            // bug used to read). alt ~= -0.61 m offset, NOT a real altitude.
            var relativeFrame = new TrajectoryPoint
            {
                ut = 21.2,
                bodyName = "Kerbin",
                latitude = 1.06,
                longitude = -15.21,
                altitude = -0.61
            };
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.Atmospheric,
                startUT = 21.2,
                endUT = 27.8,
                anchorRecordingId = "parent-rec",
                frames = new List<TrajectoryPoint> { relativeFrame },
                bodyFixedFrames = new List<TrajectoryPoint> { bodyFixedSeed }
            });

            // Recovery start state mirrors what OrbitReseed would produce from the
            // body-fixed seed: a genuinely sub-orbital ballistic descent that impacts
            // the terrain (Destroyed for the right reason).
            var recoveryStartState = new BallisticStateVector
            {
                ut = 21.2,
                bodyName = "Kerbin",
                position = new Vector3d(600961.97, 0.0, 0.0),
                velocity = new Vector3d(-130.0, 5.0, 0.0),
                orbitalFrameRotation = Quaternion.identity
            };
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) => point.ut == 21.2 ? recoveryStartState : (BallisticStateVector?)null;

            int extrapolateCallCount = 0;
            BallisticStateVector? capturedRecoveryStartState = null;
            var impactSegment = new OrbitSegment
            {
                startUT = 21.2,
                endUT = 95.0,
                bodyName = "Kerbin",
                inclination = 0.2,
                eccentricity = 0.9,
                semiMajorAxis = 350000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 3.0,
                epoch = 21.2,
                isPredicted = true
            };

            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    // Live-orbit fallback collapses to body origin (alt ~= -599034).
                    startState = new BallisticStateVector
                    {
                        ut = 21.72,
                        bodyName = "Kerbin",
                        position = new Vector3d(966.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    if (extrapolateCallCount == 1)
                    {
                        // First call: bogus live-orbit fallback -> SubSurfaceStart.
                        return BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false);
                    }

                    // Second call: recovery from the body-fixed seed -> genuine impact.
                    capturedRecoveryStartState = startState;
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 95.0,
                        terminalBodyName = "Kerbin",
                        terminalPosition = new Vector3d(600000.0, 0.0, 0.0),
                        terminalVelocity = new Vector3d(0.0, 0.0, 0.0),
                        segments = new List<OrbitSegment> { impactSegment },
                        failureReason = ExtrapolationFailureReason.None
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            // Recovery ran (2 extrapolate calls): the body-fixed surface was used.
            Assert.Equal(2, extrapolateCallCount);
            Assert.True(capturedRecoveryStartState.HasValue);
            Assert.Equal(21.2, capturedRecoveryStartState.Value.ut, 3);
            // Genuine impact terminal, NOT the bogus -599034 origin-collapse verdict.
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(95.0, result.terminalUT, 1);
            Assert.NotEqual(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Null(result.subSurfaceDestroyedBodyName);
            // The frame-resolution log shows the body-fixed altitude actually used.
            Assert.Contains(logLines, l =>
                l.Contains("Sub-surface contradiction accepted via parent-anchored body-fixed surface")
                && l.Contains("parent-anchored-debris-bodyfixed")
                && l.Contains("recordedAlt=962.0")
                && l.Contains("liveAlt=-599034"));
            Assert.Contains(logLines, l =>
                l.Contains("recovered sub-surface live-orbit fallback")
                && l.Contains("parent-anchored-debris-bodyfixed"));
            // The bogus origin-collapse classification must NOT ship.
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("parent-anchored-debris-bodyfixed"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_ParentAnchoredControlledChild_NotWronglyDestroyed()
        {
            IncompleteBallisticFinalizationResult result =
                RunParentAnchoredControlledChildRecovery(out bool built, out int extrapolateCallCount);

            Assert.True(built);
            Assert.Equal(2, extrapolateCallCount);
            // Alive: classified Orbiting, NOT wrongly Destroyed off the bogus live alt.
            Assert.Equal(TerminalState.Orbiting, result.terminalState);
            Assert.NotEqual(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("classified Destroyed by sub-surface path")
                && l.Contains("parent-anchored-controlled-child"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Start rejected: sub-surface state rec=parent-anchored-controlled-child"));
        }

        // Same recovered-Orbiting child, the other half of the contract: the recovery
        // arm must also hand back the segments it extrapolated AND stamp the terminal
        // orbit from the last of them. Without that fingerprint a recovered child ships
        // with no ghost / map orbit metadata on playback, and the cell above stays green
        // because it only reads terminalState.
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_ParentAnchoredControlledChild_SetsTerminalOrbitFromRecoveredSegment()
        {
            IncompleteBallisticFinalizationResult result =
                RunParentAnchoredControlledChildRecovery(out bool built, out int extrapolateCallCount);

            Assert.True(built);
            Assert.Equal(2, extrapolateCallCount);
            Assert.NotNull(result.appendedOrbitSegments);
            Assert.Single(result.appendedOrbitSegments);
            Assert.Equal(5000.0, result.appendedOrbitSegments[0].endUT, precision: 3);
            Assert.True(result.terminalOrbit.HasValue);
            Assert.Equal("Kerbin", result.terminalOrbit.Value.bodyName);
            Assert.Equal(700000.0, result.terminalOrbit.Value.semiMajorAxis, precision: 3);
            Assert.Equal(ControlledChildRecoveredEccentricity, result.terminalOrbit.Value.eccentricity, precision: 6);
            Assert.Equal(21.4, result.terminalOrbit.Value.epoch, precision: 3);
            // The recovery clears every field the SubSurfaceStart arm had populated.
            Assert.Null(result.subSurfaceDestroyedBodyName);
            Assert.Null(result.terminalPosition);
        }

        // Shared arrange/act for the two cells above: extracted so the second cell reads
        // the SAME recovery result rather than re-deriving a near-copy of the fixture.
        // Periapsis 700000 * (1 - 0.01) - 600000 = 93 km: clear of Kerbin's 70 km atmosphere, so
        // the recovered Orbiting verdict survives the periapsis floor (OrbitClearance).
        private const double ControlledChildRecoveredEccentricity = 0.01;

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_RecoveredOrbitingBelowDeletionAltitude_IsSubOrbital()
        {
            // Mirror of the two cells above (operator ruling 2026-09-27, owner ruling Q3): the
            // same recovery returning Orbiting on an orbit whose periapsis is under Kerbin's
            // deletion altitude (700000 * 0.87 - 600000 = 9 km) is a decaying flight. The
            // recovery path applies the same periapsis floor as commit and spawn, so it ships
            // SubOrbital with no terminal orbit rather than an Orbiting verdict the spawn would
            // refuse.
            IncompleteBallisticFinalizationResult result =
                RunParentAnchoredControlledChildRecovery(out bool built, out int extrapolateCallCount,
                    eccentricity: 0.13);

            Assert.True(built);
            Assert.Equal(2, extrapolateCallCount);
            Assert.Equal(TerminalState.SubOrbital, result.terminalState);
            Assert.False(result.terminalOrbit.HasValue);
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("downgraded to SubOrbital")
                && l.Contains("parent-anchored-controlled-child"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_RecoveredOrbitingInsideAtmosphereAboveDeletionAltitude_StaysOrbiting()
        {
            // Owner ruling Q3: periapsis 700000 * 0.95 - 600000 = 65 km is inside the atmosphere
            // but above the deletion altitude, so the recovered Orbiting verdict stands.
            IncompleteBallisticFinalizationResult result =
                RunParentAnchoredControlledChildRecovery(out bool built, out int extrapolateCallCount,
                    eccentricity: 0.05);

            Assert.True(built);
            Assert.Equal(2, extrapolateCallCount);
            Assert.Equal(TerminalState.Orbiting, result.terminalState);
            Assert.True(result.terminalOrbit.HasValue);
        }

        private IncompleteBallisticFinalizationResult RunParentAnchoredControlledChildRecovery(
            out bool built,
            out int extrapolateCallCountOut,
            double eccentricity = ControlledChildRecoveredEccentricity)
        {
            // Scenario (c): a near-parent controlled-decoupled child (IsDebris=false)
            // that does NOT crash. Same NullSolver origin-collapse on the live orbit,
            // but its body-fixed surface + recorded velocity reseed to an alive
            // (Orbiting) trajectory. The fix must classify it Orbiting, NOT Destroyed.
            var rec = new Recording
            {
                RecordingId = "parent-anchored-controlled-child",
                ParentAnchorRecordingId = "parent-rec",
                IsDebris = false,
                ExplicitStartUT = 21.2,
                ExplicitEndUT = 27.8
            };
            var bodyFixedSeed = new TrajectoryPoint
            {
                ut = 21.4,
                bodyName = "Kerbin",
                latitude = -0.0976,
                longitude = -74.5449,
                altitude = 75000.0,
                velocity = new Vector3(2300.0f, 0.0f, 0.0f)
            };
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 21.2,
                endUT = 27.8,
                anchorRecordingId = "parent-rec",
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 21.4, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = -0.5 }
                },
                bodyFixedFrames = new List<TrajectoryPoint> { bodyFixedSeed }
            });

            var recoveryStartState = new BallisticStateVector
            {
                ut = 21.4,
                bodyName = "Kerbin",
                position = new Vector3d(675000.0, 0.0, 0.0),
                velocity = new Vector3d(0.0, 2300.0, 0.0),
                orbitalFrameRotation = Quaternion.identity
            };
            IncompleteBallisticSceneExitFinalizer.TryBuildRecoveryStartStateOverrideForTesting =
                (point, _) => point.ut == 21.4 ? recoveryStartState : (BallisticStateVector?)null;

            int extrapolateCallCount = 0;
            var orbitingSegment = new OrbitSegment
            {
                startUT = 21.4,
                endUT = 5000.0,
                bodyName = "Kerbin",
                inclination = 0.1,
                eccentricity = eccentricity,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 1.0,
                argumentOfPeriapsis = 2.0,
                meanAnomalyAtEpoch = 3.0,
                epoch = 21.4,
                isPredicted = true
            };

            built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = new BallisticStateVector
                    {
                        ut = 21.92,
                        bodyName = "Kerbin",
                        position = new Vector3d(966.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    extrapolateCallCount++;
                    if (extrapolateCallCount == 1)
                    {
                        return BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false);
                    }

                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 5000.0,
                        terminalBodyName = "Kerbin",
                        terminalPosition = new Vector3d(700000.0, 0.0, 0.0),
                        terminalVelocity = new Vector3d(0.0, 2300.0, 0.0),
                        segments = new List<OrbitSegment> { orbitingSegment },
                        failureReason = ExtrapolationFailureReason.None
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            extrapolateCallCountOut = extrapolateCallCount;
            return result;
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_RecentPointFromOlderRecordingSuppressesSubSurfaceDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-older-recording-recent-point",
                ExplicitStartUT = 490.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 490.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 12000.0
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(rec, out IncompleteBallisticFinalizationResult result);

            Assert.False(built);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Contains(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-older-recording-recent-point")
                && l.Contains("recordingStartUT=490.000")
                && l.Contains("pointUT=500.000"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_BodyMismatchStillClassifiesDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-body-mismatch",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Mun",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });

            bool built = TryFinalizeNullSolverWithSubSurfaceLiveState(rec, out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-body-mismatch"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_NonCatastrophicAltitudeStillClassifiesDestroyed()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-null-solver-threshold-violation",
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 500.0,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = 57251.87
            });

            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) => new ExtrapolationResult
                {
                    terminalState = TerminalState.Destroyed,
                    terminalUT = startState.ut,
                    terminalBodyName = startState.bodyName,
                    terminalPosition = new Vector3d(599950.0, 0.0, 0.0),
                    terminalVelocity = Vector3d.zero,
                    segments = new List<OrbitSegment>(),
                    failureReason = ExtrapolationFailureReason.SubSurfaceStart
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            Assert.Equal(-50.0, result.subSurfaceDestroyedAltitude, precision: 6);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("suppressing sub-surface Destroyed")
                && l.Contains("scene-exit-null-solver-threshold-violation"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_SubSurfaceWarnsOncePerTransition()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-subsurface-warn-once",
                ExplicitEndUT = 10.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            for (int i = 0; i < 2; i++)
            {
                bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                    rec,
                    snapshot,
                    bodies,
                    delegate(out BallisticStateVector startState)
                    {
                        startState = new BallisticStateVector
                        {
                            ut = 500.0,
                            bodyName = "Kerbin",
                            position = new Vector3d(5.0, 0.0, 0.0),
                            velocity = new Vector3d(0.0, 0.0, 0.0),
                            orbitalFrameRotation = Quaternion.identity
                        };
                        return true;
                    },
                    (startState, extrapolationBodies) =>
                        BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false),
                    out IncompleteBallisticFinalizationResult result);

                Assert.True(built);
                Assert.Equal(TerminalState.Destroyed, result.terminalState);
                Assert.Equal(ExtrapolationFailureReason.SubSurfaceStart, result.extrapolationFailureReason);
            }

            int transitionWarnCount = CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=scene-exit-subsurface-warn-once");
            int lifecycleInfoCount = CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "classified Destroyed by sub-surface path",
                "rec=scene-exit-subsurface-warn-once",
                "terminalUT=500.0",
                "body=Kerbin",
                "threshold=-100.0");

            Assert.Equal(1, transitionWarnCount);
            Assert.Equal(1, lifecycleInfoCount);
        }

        /// <summary>
        /// Regression for #576: 146 paired
        /// `[Extrapolator] patched-conic snapshot failed for '<id>' with NullSolver`
        /// WARNs were emitted in the 2026-04-25 marker-validator-fix playtest, one
        /// per upstream `[PatchedSnapshot] solver unavailable` hit. The same root
        /// cause (debris/EVA-kerbal/probe vessels with no patched-conic solver by
        /// design) is now a routine verbose path. Per-(recordingId, failureReason)
        /// rate-limiting collapses repeats within the 30-second window into a
        /// single emission with `suppressed=N` suffix, while the downstream
        /// NullSolver→live-orbit fallback continues to run because only the LOG
        /// ROUTING changes.
        /// </summary>
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_VerboseRateLimitedPerRecordingAndReason()
        {
            double clockSeconds = 0.0;
            ParsekLog.ClockOverrideForTesting = () => clockSeconds;

            var rec = new Recording
            {
                RecordingId = "scene-exit-rate-limit-floor",
                ExplicitEndUT = 500.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            for (int i = 0; i < 5; i++)
            {
                clockSeconds += 0.1;
                IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                    rec,
                    snapshot,
                    bodies,
                    delegate(out BallisticStateVector startState)
                    {
                        // Mirror the destroyed-vessel fingerprint position.
                        startState = new BallisticStateVector
                        {
                            ut = 500.0,
                            bodyName = "Kerbin",
                            position = new Vector3d(5.0, 0.0, 0.0),
                            velocity = new Vector3d(0.0, 0.0, 0.0),
                            orbitalFrameRotation = Quaternion.identity
                        };
                        return true;
                    },
                    (startState, extrapolationBodies) =>
                        BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false),
                    out IncompleteBallisticFinalizationResult _);
            }

            int snapshotFailedWarnCount = CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-floor'",
                "with NullSolver");
            int snapshotFailedVerboseCount = CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-floor'",
                "with NullSolver");
            Assert.Equal(0, snapshotFailedWarnCount);
            Assert.Equal(1, snapshotFailedVerboseCount);

            // A different recording-id has its own key — its first hit must
            // emit immediately rather than being suppressed by the prior
            // recording's floor.
            var otherRec = new Recording
            {
                RecordingId = "scene-exit-rate-limit-other-recording",
                ExplicitEndUT = 500.0
            };
            clockSeconds += 0.1;
            IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                otherRec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(5.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false),
                out IncompleteBallisticFinalizationResult _);

            int otherWarnCount = CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-other-recording'",
                "with NullSolver");
            int otherVerboseCount = CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-other-recording'",
                "with NullSolver");
            Assert.Equal(0, otherWarnCount);
            Assert.Equal(1, otherVerboseCount);

            // Every hit above used NullSolver, so the REASON half of the
            // (recordingId, failureReason) key was unexercised. Fire the FIRST
            // recording twice more inside the same 30 s window with two
            // DIFFERENT failure reasons. Both are non-NullSolver, so both take
            // the WarnRateLimited arm - which keeps its own key store, so the
            // NullSolver verbose floor cannot stand in for them. With the
            // reason in the key each emits once; without it the second is
            // suppressed by the first.
            var missingBody = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.MissingPatchBody,
                Segments = new List<OrbitSegment>()
            };
            var updateFailed = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.UpdateFailed,
                Segments = new List<OrbitSegment>()
            };
            foreach (var otherReasonSnapshot in new[] { missingBody, updateFailed })
            {
                clockSeconds += 0.1;
                IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                    rec,
                    otherReasonSnapshot,
                    bodies,
                    delegate(out BallisticStateVector startState)
                    {
                        startState = new BallisticStateVector
                        {
                            ut = 500.0,
                            bodyName = "Kerbin",
                            position = new Vector3d(5.0, 0.0, 0.0),
                            velocity = new Vector3d(0.0, 0.0, 0.0),
                            orbitalFrameRotation = Quaternion.identity
                        };
                        return true;
                    },
                    (startState, extrapolationBodies) =>
                        BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            warnOnSubSurfaceStart: false),
                    out IncompleteBallisticFinalizationResult _);
            }

            Assert.Equal(1, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-floor'",
                "with MissingPatchBody"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-floor'",
                "with UpdateFailed"));
            // The NullSolver floor is untouched by the two extra hits.
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-rate-limit-floor'",
                "with NullSolver"));
        }

        /// <summary>
        /// Regression for PR #553 P2 review: the paired Extrapolator
        /// rate-limited call must use the documented 30-second window, not
        /// the 5-second default. Walking the test clock past
        /// 5 s but before 30 s and emitting another hit must NOT re-emit; the
        /// next emission only happens after the 30 s window closes.
        /// </summary>
        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_NullSolver_BetweenFiveAndThirtySeconds_RemainsSuppressed()
        {
            double clockSeconds = 0.0;
            ParsekLog.ClockOverrideForTesting = () => clockSeconds;

            var rec = new Recording
            {
                RecordingId = "scene-exit-30s-window",
                ExplicitEndUT = 500.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            // Seed: first hit always emits.
            IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec, snapshot, bodies,
                delegate(out BallisticStateVector startState)
                {
                    startState = new BallisticStateVector
                    {
                        ut = 500.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(5.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 0.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState, extrapolationBodies, warnOnSubSurfaceStart: false),
                out IncompleteBallisticFinalizationResult _);
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-30s-window'",
                "with NullSolver"));
            Assert.Equal(0, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-30s-window'",
                "with NullSolver"));

            // Helper that fires another finalisation pass with the same
            // synthetic state so each clock-tick can re-trigger the log path.
            Action fireAgain = () =>
                IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                    rec, snapshot, bodies,
                    delegate(out BallisticStateVector startState)
                    {
                        startState = new BallisticStateVector
                        {
                            ut = 500.0,
                            bodyName = "Kerbin",
                            position = new Vector3d(5.0, 0.0, 0.0),
                            velocity = new Vector3d(0.0, 0.0, 0.0),
                            orbitalFrameRotation = Quaternion.identity
                        };
                        return true;
                    },
                    (startState, extrapolationBodies) =>
                        BallisticExtrapolator.Extrapolate(
                            startState, extrapolationBodies, warnOnSubSurfaceStart: false),
                    out IncompleteBallisticFinalizationResult _);

            // Advance 10 s — past 5 s default, well below 30 s. Pre-fix would
            // have re-emitted; post-fix must remain suppressed.
            clockSeconds += 10.0;
            fireAgain();
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-30s-window'",
                "with NullSolver"));

            // 25 s total — still inside the 30 s window.
            clockSeconds += 15.0;
            fireAgain();
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "patched-conic snapshot failed for 'scene-exit-30s-window'",
                "with NullSolver"));

            // Cross 30 s — re-emit with `suppressed=2`.
            clockSeconds += 6.0; // total 31 s since seed
            fireAgain();
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("patched-conic snapshot failed for 'scene-exit-30s-window'")
                && l.Contains("with NullSolver")
                && l.Contains("suppressed=2"));
        }

        [Fact]
        public void TryCompleteFinalizationFromPatchedSnapshot_ManeuverNode_KeepsPatchesUpToTheNodeAndPropagatesFromIt()
        {
            // B12: the stock coast up to a pending maneuver node is real (nobody makes the
            // burn), so the patch that ends at the node is kept and the tail continues from
            // its end on the unburned conic; the live orbit is not resampled.
            var rec = new Recording
            {
                RecordingId = "scene-exit-maneuver-discard",
                ExplicitEndUT = 100.0
            };
            var snapshot = new PatchedConicSnapshotResult
            {
                EncounteredManeuverNode = true,
                CapturedPatchCount = 1,
                Segments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        startUT = 100.0,
                        endUT = 150.0,
                        semiMajorAxis = 250000.0,
                        eccentricity = 0.01,
                        inclination = 2.0
                    }
                }
            };
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    GravitationalParameter = 6.5138398e10,
                    Radius = 200000.0
                },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0
                }
            };

            bool sampledLiveState = false;
            bool built = IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                snapshot,
                bodies,
                delegate(out BallisticStateVector startState)
                {
                    sampledLiveState = true;
                    startState = new BallisticStateVector
                    {
                        ut = 120.0,
                        bodyName = "Kerbin",
                        position = new Vector3d(700000.0, 0.0, 0.0),
                        velocity = new Vector3d(0.0, 2200.0, 0.0),
                        orbitalFrameRotation = Quaternion.identity
                    };
                    return true;
                },
                (startState, extrapolationBodies) =>
                {
                    Assert.Equal("Mun", startState.bodyName);
                    Assert.Equal(150.0, startState.ut, 6);
                    return new ExtrapolationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 240.0,
                        terminalBodyName = "Mun",
                        segments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Mun",
                                startUT = 150.0,
                                endUT = 240.0,
                                semiMajorAxis = 250000.0,
                                eccentricity = 0.01,
                                inclination = 2.0,
                                isPredicted = true
                            }
                        }
                    };
                },
                out IncompleteBallisticFinalizationResult result);

            Assert.True(built);
            Assert.False(sampledLiveState);
            Assert.Equal(1, result.patchedSegmentCount);
            Assert.Equal(1, result.extrapolatedSegmentCount);
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(240.0, result.terminalUT);
            Assert.Equal(2, result.appendedOrbitSegments.Count);
            Assert.Equal(100.0, result.appendedOrbitSegments[0].startUT);
            Assert.Equal(150.0, result.appendedOrbitSegments[0].endUT);
            Assert.Equal(150.0, result.appendedOrbitSegments[1].startUT);
            Assert.All(result.appendedOrbitSegments, segment => Assert.Equal("Mun", segment.bodyName));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][PatchedSnapshot]") &&
                l.Contains("scene-exit-maneuver-discard") &&
                l.Contains("maneuver-node boundary detected") &&
                l.Contains("keeping 1 stock patch(es) up to the node at UT=150.0"));
        }

        [Fact]
        public void TryBuildStartStateFromSegment_CopiesOrbitalFrameRotation()
        {
            var frozenRotation = new UnityEngine.Quaternion(0.2f, -0.4f, 0.3f, 0.8f);
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0
                }
            };
            var segment = new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
                semiMajorAxis = 700000.0,
                eccentricity = 0.01,
                inclination = 0.0,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.0,
                epoch = 100.0,
                orbitalFrameRotation = frozenRotation
            };

            bool built = IncompleteBallisticSceneExitFinalizer.TryBuildStartStateFromSegment(
                segment,
                bodies,
                out BallisticStateVector startState);

            Assert.True(built);
            Assert.Equal(frozenRotation.x, startState.orbitalFrameRotation.x);
            Assert.Equal(frozenRotation.y, startState.orbitalFrameRotation.y);
            Assert.Equal(frozenRotation.z, startState.orbitalFrameRotation.z);
            Assert.Equal(frozenRotation.w, startState.orbitalFrameRotation.w);
        }

        [Fact]
        public void SeedPredictedSegmentOrbitalFrameRotations_PreservesBoundaryWorldRotationAcrossSegments()
        {
            var frozenWorldRotation = new UnityEngine.Quaternion(0.2f, -0.4f, 0.3f, 0.8f);
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0
                },
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    GravitationalParameter = 6.5138398e10,
                    Radius = 200000.0
                }
            };
            var segments = new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    bodyName = "Kerbin",
                    startUT = 100.0,
                    endUT = 200.0,
                    semiMajorAxis = 700000.0,
                    eccentricity = 0.01,
                    inclination = 0.0,
                    longitudeOfAscendingNode = 0.0,
                    argumentOfPeriapsis = 0.0,
                    meanAnomalyAtEpoch = 0.0,
                    epoch = 100.0
                },
                new OrbitSegment
                {
                    bodyName = "Mun",
                    startUT = 200.0,
                    endUT = 260.0,
                    semiMajorAxis = 260000.0,
                    eccentricity = 0.02,
                    inclination = 1.0,
                    longitudeOfAscendingNode = 20.0,
                    argumentOfPeriapsis = 30.0,
                    meanAnomalyAtEpoch = 0.1,
                    epoch = 200.0
                }
            };

            IncompleteBallisticSceneExitFinalizer.SeedPredictedSegmentOrbitalFrameRotations(
                "scene-exit-snapshot-ofr",
                segments,
                frozenWorldRotation,
                bodies);

            Assert.True(BallisticExtrapolator.HasOrbitalFrameRotation(segments[0].orbitalFrameRotation));
            Assert.True(BallisticExtrapolator.HasOrbitalFrameRotation(segments[1].orbitalFrameRotation));
            Assert.True(BallisticExtrapolator.TryPropagate(
                segments[0],
                bodies["Kerbin"].GravitationalParameter,
                segments[0].startUT,
                out Vector3d startPosition,
                out Vector3d startVelocity));
            Assert.True(BallisticExtrapolator.TryPropagate(
                segments[0],
                bodies["Kerbin"].GravitationalParameter,
                segments[0].endUT,
                out Vector3d firstBoundaryPosition,
                out Vector3d firstBoundaryVelocity));
            Assert.True(BallisticExtrapolator.TryPropagate(
                segments[1],
                bodies["Mun"].GravitationalParameter,
                segments[1].startUT,
                out Vector3d secondStartPosition,
                out Vector3d secondStartVelocity));

            // Decoded in the producer's own calibrated frame (run 2026-08-04_2142, moved to
            // WORLD/WORLD on branch `orbital-rotation-frame`): the seeded rotation is relative
            // to a WORLD radial + WORLD velocity, so BOTH halves are unswizzled - exactly what
            // SeedPredictedSegmentOrbitalFrameRotations does internally, and what the
            // playback consumer (ParsekFlight.ComputeOrbitalRotation) does. Decoding with a
            // raw Zup half reads the rotation in a frame nothing writes it in.
            var startWorldRotation = BallisticExtrapolator.ResolveWorldRotation(
                segments[0].orbitalFrameRotation,
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(startPosition),
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(startVelocity));
            var firstBoundaryWorldRotation = BallisticExtrapolator.ResolveWorldRotation(
                segments[0].orbitalFrameRotation,
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(firstBoundaryPosition),
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(firstBoundaryVelocity));
            var secondStartWorldRotation = BallisticExtrapolator.ResolveWorldRotation(
                segments[1].orbitalFrameRotation,
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(secondStartPosition),
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(secondStartVelocity));

            AssertQuaternionEquivalent(frozenWorldRotation, startWorldRotation);
            AssertQuaternionEquivalent(firstBoundaryWorldRotation, secondStartWorldRotation);
        }

        /// <summary>
        /// SITE 4 (frame calibration, run 2026-08-04_2142), headless half of the in-game
        /// <c>FrameCalibration_Site4_*</c> probe: the attitude the finalizer seeds onto a
        /// predicted segment must come back out of the PLAYBACK consumer unchanged.
        /// <para>
        /// The consumer is modelled rather than called: <c>ParsekFlight.ComputeOrbitalRotation</c>
        /// needs a live KSP <c>Orbit</c> and goes through <c>Quaternion.LookRotation</c>, so
        /// this cell reproduces its <c>hasOfr</c> branch exactly -
        /// <c>orbFrame = LookRotation(worldVelocity, (worldPos - bodyPos).normalized)</c> then
        /// <c>orbFrame * segment.orbitalFrameRotation</c> - using the pure-math
        /// <see cref="TrajectoryMath.PureLookRotation"/> the production frame builder itself
        /// uses. <c>worldPos - bodyPos</c> IS the unswizzled propagated position, which is
        /// the whole content of the calibration; since branch <c>orbital-rotation-frame</c>
        /// the velocity is unswizzled too, on BOTH sides, so the frame is world/world end to
        /// end. The live cell keeps the end-to-end claim; this one keeps it from silently
        /// regressing between flights.
        /// </para>
        /// <para>
        /// The anti-vacuity half re-seeds with a RAW Zup radial (the pre-fix producer) and
        /// requires the round trip to break by tens of degrees - the shape of the 133.123 deg
        /// the in-game probe measured.
        /// </para>
        /// <para>
        /// WHAT THIS CELL CANNOT SEE, stated so it is not read as more than it is: it reaches the
        /// segment's state through the SAME <c>TwoBodyOrbit</c> propagation the producer uses, so
        /// any disagreement between that propagation and stock <c>Orbit</c>'s cancels inside the
        /// fixture. That is exactly how the <c>Planetarium.Zup</c> polar rotation stayed invisible
        /// here while the in-game probe kept measuring it (131.066 deg in run 2026-08-04_2224).
        /// The claim that the producer cancels through a STOCK-frame consumer lives in
        /// <c>StockOrbitFrameSeamTests</c>, which installs a real non-identity
        /// <c>Planetarium.Zup</c> and models the consumer off stock's own element-to-state chain.
        /// Since Finding A (2026-08-05, branch <c>twobody-element-frame</c>) the element-frame
        /// crossing lives at ONE boundary - <c>TwoBodyOrbit</c>'s segment I/O - so the propagation
        /// this cell reaches through IS stock's frame. The blind spot is unchanged though: a round
        /// trip that reaches both ends through one implementation can only test the encoding,
        /// never the frame.
        /// </para>
        /// </summary>
        [Fact]
        public void SeedPredictedSegmentOrbitalFrameRotations_RoundTripsThroughThePlaybackConsumerFrame()
        {
            var frozenWorldRotation = new UnityEngine.Quaternion(0.2f, -0.4f, 0.3f, 0.8f);
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0
                }
            };
            var segments = new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    bodyName = "Kerbin",
                    startUT = 100.0,
                    endUT = 200.0,
                    semiMajorAxis = 700000.0,
                    eccentricity = 0.01,
                    inclination = 35.0,
                    longitudeOfAscendingNode = 128.0,
                    argumentOfPeriapsis = 77.0,
                    meanAnomalyAtEpoch = 0.4,
                    epoch = 100.0
                }
            };

            IncompleteBallisticSceneExitFinalizer.SeedPredictedSegmentOrbitalFrameRotations(
                "scene-exit-site4-round-trip",
                segments,
                frozenWorldRotation,
                bodies);

            Assert.True(BallisticExtrapolator.HasOrbitalFrameRotation(segments[0].orbitalFrameRotation));
            Assert.True(BallisticExtrapolator.TryPropagate(
                segments[0],
                bodies["Kerbin"].GravitationalParameter,
                segments[0].startUT,
                out Vector3d startPosition,
                out Vector3d startVelocity));

            AssertQuaternionEquivalent(
                frozenWorldRotation,
                ResolveThroughPlaybackConsumerFrame(
                    segments[0].orbitalFrameRotation,
                    TrajectoryMath.SwizzleZupBodyRelativeToWorld(startPosition),
                    startVelocity));

            // Anti-vacuity: the pre-fix producer (raw Zup RADIAL) against the same consumer.
            // The velocity half is held at the shipping world convention so the only thing
            // varied is the radial - this cell's subject is the site-4 position calibration,
            // not the later fifth-frame-mismatch velocity correction, which has its own cells
            // in StockOrbitElementFrameParityTests.
            Quaternion preFixOrbitalFrameRotation = BallisticExtrapolator.ComputeOrbitalFrameRotationFromState(
                frozenWorldRotation,
                startPosition,
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(startVelocity));
            Quaternion preFixResolved = ResolveThroughPlaybackConsumerFrame(
                preFixOrbitalFrameRotation,
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(startPosition),
                startVelocity);
            Quaternion expected = NormalizeAndCanonicalizeQuaternion(frozenWorldRotation);
            Quaternion actual = NormalizeAndCanonicalizeQuaternion(preFixResolved);
            float dot = Mathf.Abs(
                (expected.x * actual.x)
                + (expected.y * actual.y)
                + (expected.z * actual.z)
                + (expected.w * actual.w));
            Assert.True(dot < 0.99f,
                $"the pre-fix producer frame still round-trips (dot={dot}); this fixture no "
                + "longer discriminates the frame the calibration measured");
        }

        /// <summary>
        /// The <c>hasOfr</c> branch of <c>ParsekFlight.ComputeOrbitalRotation</c>, verbatim,
        /// including its PARAMETER contract: the radial offset arrives already in Y-up world
        /// axes, the velocity arrives ZUP-swizzled body-relative (straight off
        /// <c>Orbit.getOrbitalVelocityAtUT</c>, which is what every production call site holds)
        /// and is lifted to world HERE, exactly as the production consumer does since branch
        /// <c>orbital-rotation-frame</c>. Then apply the stored orbital-frame-relative rotation.
        /// </summary>
        private static Quaternion ResolveThroughPlaybackConsumerFrame(
            Quaternion orbitalFrameRotation,
            Vector3d worldRadialOffset,
            Vector3d zupVelocity)
        {
            Vector3 velocityNormalized =
                ((Vector3)TrajectoryMath.SwizzleZupBodyRelativeToWorld(zupVelocity)).normalized;
            Vector3 radialOut = ((Vector3)worldRadialOffset).normalized;
            Assert.True(Mathf.Abs(Vector3.Dot(velocityNormalized, radialOut)) <= 0.99f,
                "fixture drove the consumer into its near-parallel LookRotation fallback; "
                + "the round trip would not be measuring the orbital frame");
            Quaternion orbFrame = TrajectoryMath.PureLookRotation(velocityNormalized, radialOut);
            return TrajectoryMath.PureMultiply(orbFrame, orbitalFrameRotation);
        }

        [Fact]
        public void SeedPredictedSegmentOrbitalFrameRotations_StableRepeatsLogOnce()
        {
            var frozenWorldRotation = new UnityEngine.Quaternion(0.2f, -0.4f, 0.3f, 0.8f);
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0
                }
            };

            Func<List<OrbitSegment>> makeSegments = () => new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    bodyName = "Kerbin",
                    startUT = 100.0,
                    endUT = 200.0,
                    semiMajorAxis = 700000.0,
                    eccentricity = 0.01,
                    inclination = 0.0,
                    longitudeOfAscendingNode = 0.0,
                    argumentOfPeriapsis = 0.0,
                    meanAnomalyAtEpoch = 0.0,
                    epoch = 100.0
                }
            };

            for (int i = 0; i < 5; i++)
            {
                IncompleteBallisticSceneExitFinalizer.SeedPredictedSegmentOrbitalFrameRotations(
                    "scene-exit-stable-ofr",
                    makeSegments(),
                    frozenWorldRotation,
                    bodies);
            }

            Assert.Equal(1, logLines.Count(l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("seeded orbital-frame rotation on 1/1 predicted segments")
                && l.Contains("scene-exit-stable-ofr")));
        }

        [Fact]
        public void TryApply_HookDecline_LogsWhenUsingNonTestHook()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeHook =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-decline"
            };

            bool applied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 200.0,
                logContext: "SceneExitTests");

            Assert.False(applied);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]") &&
                l.Contains("incomplete-ballistic finalization hook declined") &&
                l.Contains("scene-exit-decline"));
        }

        private static void AssertQuaternionEquivalent(
            Quaternion expected,
            Quaternion actual,
            float tolerance = 0.0001f)
        {
            expected = NormalizeAndCanonicalizeQuaternion(expected);
            actual = NormalizeAndCanonicalizeQuaternion(actual);
            float dot = Mathf.Abs(
                (expected.x * actual.x)
                + (expected.y * actual.y)
                + (expected.z * actual.z)
                + (expected.w * actual.w));
            Assert.True(
                1f - dot < tolerance,
                $"dot={dot} expected={expected} actual={actual}");
        }

        private static Quaternion NormalizeAndCanonicalizeQuaternion(Quaternion quaternion)
        {
            float magnitude = Mathf.Sqrt(
                quaternion.x * quaternion.x
                + quaternion.y * quaternion.y
                + quaternion.z * quaternion.z
                + quaternion.w * quaternion.w);
            if (magnitude > 1e-6f)
            {
                quaternion = new Quaternion(
                    quaternion.x / magnitude,
                    quaternion.y / magnitude,
                    quaternion.z / magnitude,
                    quaternion.w / magnitude);
            }

            if (quaternion.w < 0f
                || (quaternion.w == 0f
                    && (quaternion.z < 0f
                        || (quaternion.z == 0f
                            && (quaternion.y < 0f
                                || (quaternion.y == 0f && quaternion.x < 0f))))))
            {
                quaternion = new Quaternion(
                    -quaternion.x,
                    -quaternion.y,
                    -quaternion.z,
                    -quaternion.w);
            }

            return quaternion;
        }

        [Fact]
        public void TryApply_DefaultPath_FlightGlobalsUnavailable_DeclinesAndLogs()
        {
            var rec = new Recording
            {
                RecordingId = "scene-exit-headless"
            };

            bool applied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 200.0,
                logContext: "SceneExitTests");

            Assert.False(applied);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]") &&
                l.Contains("scene-exit-headless") &&
                l.Contains("FlightGlobals runtime unavailable") &&
                l.Contains("skipping default scene-exit extrapolation"));
        }

        [Fact]
        public void IsFlightGlobalsRuntimeAvailable_TransientUnavailableProbe_IsNotCached()
        {
            int probeCount = 0;
            IncompleteBallisticSceneExitFinalizer.FlightGlobalsRuntimeAvailabilityOverrideForTesting = () =>
            {
                probeCount++;
                if (probeCount == 1)
                    return (false, false, "fetch=true, ready=false");
                return (true, true, "fetch=true, ready=true");
            };

            Assert.False(IncompleteBallisticSceneExitFinalizer.IsFlightGlobalsRuntimeAvailable("first"));
            Assert.True(IncompleteBallisticSceneExitFinalizer.IsFlightGlobalsRuntimeAvailable("second"));
            Assert.Equal(2, probeCount);
        }

        [Fact]
        public void IsFlightGlobalsRuntimeAvailable_PermanentFailureProbe_IsCached()
        {
            int probeCount = 0;
            IncompleteBallisticSceneExitFinalizer.FlightGlobalsRuntimeAvailabilityOverrideForTesting = () =>
            {
                probeCount++;
                return (false, true, "TypeInitializationException");
            };

            Assert.False(IncompleteBallisticSceneExitFinalizer.IsFlightGlobalsRuntimeAvailable("first"));
            Assert.False(IncompleteBallisticSceneExitFinalizer.IsFlightGlobalsRuntimeAvailable("second"));
            Assert.Equal(1, probeCount);
        }

        [Fact]
        public void TryApply_RejectsUnsetTerminalState()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalUT = 260.0
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-unset-terminal",
                ExplicitEndUT = 200.0
            };

            bool applied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 200.0,
                logContext: "SceneExitTests");

            Assert.False(applied);
            Assert.False(rec.TerminalStateValue.HasValue);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][ERROR][Extrapolator]") &&
                l.Contains("scene-exit-unset-terminal") &&
                l.Contains("terminalState was unset/default"));
        }

        [Fact]
        public void TryApply_RejectsInvalidTerminalState()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = (TerminalState)999,
                        terminalUT = 260.0
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-invalid-terminal",
                ExplicitEndUT = 200.0
            };

            bool applied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 200.0,
                logContext: "SceneExitTests");

            Assert.False(applied);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][ERROR][Extrapolator]") &&
                l.Contains("scene-exit-invalid-terminal") &&
                l.Contains("terminalState=999 was invalid"));
        }

        [Fact]
        public void TryApply_RejectsTerminalUtThatMovesBackwardBeforeCurrentEnd()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 239.0
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-non-monotonic",
                ExplicitEndUT = 240.0
            };

            bool applied = IncompleteBallisticSceneExitFinalizer.TryApply(
                rec,
                vessel: null,
                commitUT: 200.0,
                logContext: "SceneExitTests");

            Assert.False(applied);
            Assert.Equal(240.0, rec.EndUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][ERROR][Extrapolator]") &&
                l.Contains("scene-exit-non-monotonic") &&
                l.Contains("terminalUT=239.0 moved backward before max(commitUT=200.0, currentEndUT=240.0)"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SceneExitHook_PreservesHookPopulatedTerminalOrbitMetadata()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    recording.TerminalOrbitBody = "Mun";
                    recording.TerminalOrbitSemiMajorAxis = 250000.0;
                    recording.TerminalOrbitEccentricity = 0.02;
                    recording.TerminalOrbitInclination = 5.0;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 350.0,
                        vesselSnapshot = MakeSnapshot("ORBITING")
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-preserve-orbit",
                VesselPersistentId = 0,
                ChildBranchPointId = null
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
                semiMajorAxis = 700000.0,
                eccentricity = 0.1,
                inclination = 0.5
            });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.True(skipLiveResnapshot);
            Assert.Equal("Mun", rec.TerminalOrbitBody);
            Assert.Equal(250000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Equal(0.02, rec.TerminalOrbitEccentricity);
            Assert.Equal(5.0, rec.TerminalOrbitInclination);
            Assert.Contains(logLines, l =>
                l.Contains("preserving scene-exit terminal orbit") &&
                l.Contains("scene-exit-preserve-orbit"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SceneExitHook_SameUtPointAnchor_StaysOnSceneExitPreservePath()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    recording.TerminalOrbitBody = "Mun";
                    recording.TerminalOrbitSemiMajorAxis = 250000.0;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 350.0,
                        vesselSnapshot = MakeSnapshot("ORBITING")
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-preserve-same-ut-point-anchor",
                VesselPersistentId = 0,
                ChildBranchPointId = null
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Mun" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
                semiMajorAxis = 700000.0
            });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.True(skipLiveResnapshot);
            Assert.Equal("Mun", rec.TerminalOrbitBody);
            Assert.Equal(250000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Contains(logLines, l =>
                l.Contains("preserving scene-exit terminal orbit") &&
                l.Contains("scene-exit-preserve-same-ut-point-anchor"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("same-UT point-anchored terminal orbit") &&
                l.Contains("scene-exit-preserve-same-ut-point-anchor"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("PopulateTerminalOrbitFromLastSegment") &&
                l.Contains("scene-exit-preserve-same-ut-point-anchor"));
        }

        [Fact]
        public void FinalizeIndividualRecording_SceneExitHook_DoesNotTreatStaleTerminalOrbitAsHookAuthored()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 350.0,
                        vesselSnapshot = MakeSnapshot("ORBITING"),
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = 200.0,
                                endUT = 350.0,
                                semiMajorAxis = 725000.0,
                                eccentricity = 0.03,
                                inclination = 2.5
                            }
                        }
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-stale-orbit",
                VesselPersistentId = 0,
                ChildBranchPointId = null,
                TerminalOrbitBody = "Eve",
                TerminalOrbitSemiMajorAxis = 999999.0,
                TerminalOrbitEccentricity = 0.9,
                TerminalOrbitInclination = 12.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
                semiMajorAxis = 700000.0,
                eccentricity = 0.1,
                inclination = 0.5
            });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.True(skipLiveResnapshot);
            Assert.Equal("Kerbin", rec.TerminalOrbitBody);
            Assert.Equal(725000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Equal(0.03, rec.TerminalOrbitEccentricity);
            Assert.Equal(2.5, rec.TerminalOrbitInclination);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("preserving scene-exit terminal orbit") &&
                l.Contains("scene-exit-stale-orbit"));
            Assert.Contains(logLines, l =>
                l.Contains("backfilled TerminalOrbitBody=Kerbin") &&
                l.Contains("scene-exit-stale-orbit"));
        }

        [Fact]
        public void FinalizeIndividualRecording_GhostOnlySurfaceHook_PreservesExistingSurfaceMetadataAndLogs()
        {
            IncompleteBallisticSceneExitFinalizer.TryFinalizeOverrideForTesting =
                (Recording recording, Vessel vessel, double commitUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Landed,
                        terminalUT = 280.0,
                        ghostVisualSnapshot = MakeSnapshot("LANDED")
                    };
                    return true;
                };

            var rec = new Recording
            {
                RecordingId = "scene-exit-ghost-surface",
                VesselPersistentId = 0,
                ChildBranchPointId = null,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = 1.25,
                    longitude = -74.5,
                    altitude = 12.0,
                    rotation = UnityEngine.Quaternion.identity,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 8.5
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5.0, bodyName = "Kerbin" });

            bool skipLiveResnapshot = ParsekFlight.FinalizeIndividualRecording(
                rec, commitUT: 200.0, isSceneExit: true);

            Assert.False(skipLiveResnapshot);
            Assert.True(rec.TerminalPosition.HasValue);
            Assert.Equal(12.0, rec.TerminalPosition.Value.altitude);
            Assert.Equal(8.5, rec.TerrainHeightAtEnd);
            Assert.NotNull(rec.GhostVisualSnapshot);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][Extrapolator]") &&
                l.Contains("scene-exit-ghost-surface") &&
                l.Contains("keeping existing surface metadata"));
        }

        [Fact]
        public void RefreshActiveEffectiveLeafSnapshot_ExtendedLifetime_SkipsLiveResnapshot()
        {
            var tree = new RecordingTree
            {
                Id = "tree-1",
                TreeName = "Scene Exit Tree"
            };

            var active = new Recording
            {
                RecordingId = "active-tail",
                TreeId = tree.Id,
                VesselPersistentId = 100,
                ChildBranchPointId = "bp-1",
                TerminalStateValue = TerminalState.Orbiting
            };
            var child = new Recording
            {
                RecordingId = "child-debris",
                TreeId = tree.Id,
                VesselPersistentId = 200
            };
            tree.Recordings[active.RecordingId] = active;
            tree.Recordings[child.RecordingId] = child;
            tree.ActiveRecordingId = active.RecordingId;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-1",
                ChildRecordingIds = new List<string> { child.RecordingId }
            });

            ParsekFlight.RefreshActiveEffectiveLeafSnapshot(
                tree,
                isSceneExit: true,
                sceneExitLifetimeExtendedIds: new HashSet<string>(StringComparer.Ordinal)
                {
                    active.RecordingId
                });

            Assert.Contains(logLines, l =>
                l.Contains("active effective leaf 'active-tail'") &&
                l.Contains("uses scene-exit extended lifetime") &&
                l.Contains("skipping live re-snapshot"));
        }

        private int CountLogLines(params string[] requiredFragments)
        {
            int count = 0;
            for (int i = 0; i < logLines.Count; i++)
            {
                bool matches = true;
                for (int j = 0; j < requiredFragments.Length; j++)
                {
                    if (!logLines[i].Contains(requiredFragments[j]))
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                    count++;
            }

            return count;
        }

        private static bool TryFinalizeNullSolverWithSubSurfaceLiveState(
            Recording rec,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryFinalizeNullSolverWithSubSurfaceLiveState(rec, null, out result);
        }

        private static bool TryFinalizeNullSolverWithSubSurfaceLiveState(
            Recording rec,
            RecordingTree tree,
            out IncompleteBallisticFinalizationResult result)
        {
            return IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec,
                NullSolverSnapshot(),
                KerbinBodies(),
                delegate(out BallisticStateVector startState)
                {
                    startState = MakeSubSurfaceKerbinStartState();
                    return true;
                },
                (startState, extrapolationBodies) =>
                    BallisticExtrapolator.Extrapolate(
                        startState,
                        extrapolationBodies,
                        warnOnSubSurfaceStart: false),
                tree,
                out result);
        }

        private static Recording MakeTreeRecording(string recordingId)
        {
            return new Recording
            {
                RecordingId = recordingId,
                TreeId = "tree-eva-nullsolver",
                VesselName = recordingId,
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 500.0
            };
        }

        private static Recording MakeParentRecordingWithStructuralPoint(
            string recordingId,
            double pointUT,
            double altitude)
        {
            Recording parent = MakeTreeRecording(recordingId);
            parent.Points.Add(FlightRecorder.ApplyStructuralEventFlag(new TrajectoryPoint
            {
                ut = pointUT,
                bodyName = "Kerbin",
                latitude = -0.11,
                longitude = -70.02,
                altitude = altitude
            }));
            return parent;
        }

        private static Recording MakeEvaChildRecording(
            string recordingId,
            string siblingRecordingId,
            string parentBranchPointId)
        {
            Recording child = MakeTreeRecording(recordingId);
            child.EvaCrewName = "Bill Kerman";
            child.ParentRecordingId = siblingRecordingId;
            child.ParentBranchPointId = parentBranchPointId;
            return child;
        }

        private static RecordingTree MakeEvaBranchTree(
            Recording parent,
            Recording sibling,
            Recording child,
            string branchPointId)
        {
            var tree = new RecordingTree
            {
                Id = "tree-eva-nullsolver",
                TreeName = "EVA NullSolver",
                RootRecordingId = parent.RecordingId,
                ActiveRecordingId = sibling.RecordingId
            };
            tree.AddOrReplaceRecording(parent);
            tree.AddOrReplaceRecording(sibling);
            tree.AddOrReplaceRecording(child);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = branchPointId,
                UT = 500.0,
                Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { sibling.RecordingId, child.RecordingId }
            });
            return tree;
        }

        private static BallisticStateVector MakeSubSurfaceKerbinStartState()
        {
            return new BallisticStateVector
            {
                ut = 500.0,
                bodyName = "Kerbin",
                position = new Vector3d(5.0, 0.0, 0.0),
                velocity = new Vector3d(0.0, 0.0, 0.0),
                orbitalFrameRotation = Quaternion.identity
            };
        }

        private static PatchedConicSnapshotResult NullSolverSnapshot()
        {
            return new PatchedConicSnapshotResult
            {
                FailureReason = PatchedConicSnapshotFailureReason.NullSolver,
                Segments = new List<OrbitSegment>()
            };
        }

        private static Dictionary<string, ExtrapolationBody> KerbinBodies()
        {
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    GravitationalParameter = 3.5316e12,
                    Radius = 600000.0,
                    AtmosphereDepth = 70000.0,
                    DeletionAltitude = OrbitClearanceTestValues.KerbinDeletionAltitude
                }
            };
        }

        private static ConfigNode MakeSnapshot(string sit)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("sit", sit);
            return node;
        }

        private static ConfigNode MakeSnapshotWithPart(string sit)
        {
            ConfigNode node = MakeSnapshot(sit);
            ConfigNode part = node.AddNode("PART");
            part.AddValue("name", "kerbalEVA");
            part.AddValue("persistentId", "100000");
            return node;
        }

        private static int CountPartNodes(ConfigNode snapshot)
        {
            return snapshot?.GetNodes("PART")?.Length ?? 0;
        }

        private static OrbitSegment MakePredictedSegmentForReseedTest(
            double startUT,
            double endUT)
        {
            return new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = startUT,
                endUT = endUT,
                inclination = 1.0,
                eccentricity = 0.05,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 2.0,
                argumentOfPeriapsis = 3.0,
                meanAnomalyAtEpoch = 4.0,
                epoch = startUT,
                isPredicted = true
            };
        }

        private static RecordingFinalizationCache MakeDestroyedCache(
            string recordingId,
            uint vesselPersistentId,
            double terminalUT)
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = recordingId,
                VesselPersistentId = vesselPersistentId,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                CachedAtUT = terminalUT - 5.0,
                RefreshReason = "test-cache",
                LastObservedUT = terminalUT - 5.0,
                LastObservedBodyName = "Kerbin",
                LastSituation = Vessel.Situations.FLYING,
                LastWasInAtmosphere = true,
                TailStartsAtUT = 100.0,
                TerminalUT = terminalUT,
                TerminalState = TerminalState.Destroyed,
                TerminalBodyName = "Kerbin"
            };
            cache.PredictedSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = terminalUT,
                semiMajorAxis = 700000.0,
                eccentricity = 0.1,
                inclination = 2.0,
                isPredicted = true
            });
            return cache;
        }

        [Fact]
        public void ClearStaleDestroyedTerminalForResume_RecordingWithDestroyedVerdict_ClearsAndReleasesShortCircuit()
        {
            // Regression for the FinalizerCache sticky-Destroyed bug: a transient
            // NullSolver event mid-flight stamped TerminalStateValue=Destroyed
            // via the sub-surface path. After the player rewinds and resumes
            // flight, we must clear the stale verdict so subsequent FinalizerCache
            // refreshes can re-evaluate the (now alive) vessel.
            var rec = new Recording
            {
                RecordingId = "stale-destroyed-rec",
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = 159.7
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 159.0, altitude = 80000.0, bodyName = "Kerbin" });

            // Pre-condition: the short-circuit fires while the verdict is sticky.
            Assert.True(IncompleteBallisticSceneExitFinalizer.IsAlreadyClassifiedDestroyed(rec));

            bool cleared = IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                rec,
                "RestoreActiveTreeFromPending");

            Assert.True(cleared);
            Assert.False(rec.TerminalStateValue.HasValue);
            Assert.True(double.IsNaN(rec.ExplicitEndUT));
            // Post-condition: the short-circuit no longer fires, so the cache producer
            // can re-evaluate the recording from the live vessel state.
            Assert.False(IncompleteBallisticSceneExitFinalizer.IsAlreadyClassifiedDestroyed(rec));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][Extrapolator]") &&
                l.Contains("RestoreActiveTreeFromPending") &&
                l.Contains("cleared stale Destroyed terminal for resume") &&
                l.Contains("rec=stale-destroyed-rec") &&
                l.Contains("previousTerminalUT=159.7"));
        }

        [Fact]
        public void ClearStaleDestroyedTerminalForResume_RecordingWithoutTerminalState_NoOp()
        {
            // Recording that hasn't been finalized yet — never had a Destroyed
            // verdict, so ClearStaleDestroyedTerminalForResume must do nothing
            // and emit no log line.
            var rec = new Recording
            {
                RecordingId = "live-rec-not-destroyed",
                ExplicitEndUT = double.NaN
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 5000.0, bodyName = "Kerbin" });

            bool cleared = IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                rec,
                "RestoreActiveTreeFromPending");

            Assert.False(cleared);
            Assert.False(rec.TerminalStateValue.HasValue);
            Assert.True(double.IsNaN(rec.ExplicitEndUT));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("cleared stale Destroyed terminal for resume"));
        }

        [Fact]
        public void ClearStaleDestroyedTerminalForResume_RecordingWithOrbitingVerdict_NoOpAndKeepsVerdict()
        {
            // Only Destroyed verdicts trigger the short-circuit, so only Destroyed
            // verdicts get cleared. A legitimate Orbiting/Landed/Splashed verdict
            // must survive (it represents a real terminal classification that
            // ghost playback / spawning depend on).
            var rec = new Recording
            {
                RecordingId = "orbiting-rec",
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitEndUT = 500.0
            };

            bool cleared = IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                rec,
                "RestoreActiveTreeFromPending");

            Assert.False(cleared);
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Equal(500.0, rec.ExplicitEndUT);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("cleared stale Destroyed terminal for resume"));
        }

        [Fact]
        public void ClearStaleDestroyedTerminalForResume_NullRecording_ReturnsFalseSafely()
        {
            bool cleared = IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                null,
                "RestoreActiveTreeFromPending");

            Assert.False(cleared);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("cleared stale Destroyed terminal for resume"));
        }

        [Fact]
        public void ClearStaleDestroyedTerminalForResume_AfterClear_FinalizerCacheRefreshNoLongerShortCircuits()
        {
            // End-to-end: with a stale Destroyed verdict, TryBuildAlreadyClassifiedDestroyedSkip
            // returns true (cache short-circuits). After ClearStaleDestroyedTerminalForResume,
            // it returns false — releasing the cache to do a real refresh.
            var rec = new Recording
            {
                RecordingId = "end-to-end-rec",
                VesselPersistentId = 12345u,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = 150.0
            };

            bool skipsBefore = RecordingFinalizationCacheProducer.TryBuildAlreadyClassifiedDestroyedSkip(
                rec,
                vesselPid: 12345u,
                owner: FinalizationCacheOwner.ActiveRecorder,
                refreshUT: 200.0,
                reason: "test-before-clear",
                cache: out _);
            Assert.True(skipsBefore);

            bool cleared = IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                rec,
                "RestoreActiveTreeFromPending");
            Assert.True(cleared);

            bool skipsAfter = RecordingFinalizationCacheProducer.TryBuildAlreadyClassifiedDestroyedSkip(
                rec,
                vesselPid: 12345u,
                owner: FinalizationCacheOwner.ActiveRecorder,
                refreshUT: 200.0,
                reason: "test-after-clear",
                cache: out _);
            Assert.False(skipsAfter);
        }
    }
}
