using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Highest-fidelity-wins merge algorithm. Takes a RecordingTree and produces
    /// one merged Recording per vessel with non-overlapping TrackSections selected
    /// by source priority: Active > Background > Checkpoint.
    /// </summary>
    internal static partial class SessionMerger
    {
        private const string Tag = "Merger";
        private const double OrbitUtTolerance = 1e-6;
        private const double OrbitScalarTolerance = 1e-9;
        private const double OrbitDistanceTolerance = 1e-6;
        private const double OrbitVectorTolerance = 1e-6;
        private const double BoundaryPointUtTolerance = 1e-6;
        private const double RelativeAnchorLocalDeltaMaxDtSeconds = 0.001;

        private const double UnknownBodyRadiusMeters = 600000.0;

        /// <summary>Test seam: stands in for the live body registry (null = no such body).</summary>
        [ThreadStatic]
        internal static Func<string, double?> LiveBodyRadiusReaderForTesting;

        /// <summary>
        /// The body's equatorial radius: the live body first (a planet pack adds bodies and
        /// resizes stock ones), then the stock table, then Kerbin's for a name neither knows.
        /// </summary>
        private static double GetBodyRadius(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return UnknownBodyRadiusMeters;
            Func<string, double?> reader = LiveBodyRadiusReaderForTesting;
            double? injected = reader != null ? reader(bodyName) : null;
            double radius = injected ?? RecordingOptimizer.ResolveBodyFacts(bodyName).Radius;
            if (radius > 0.0 && IsFinite(radius))
                return radius;
            ParsekLog.WarnRateLimited(Tag, "unknown-body-radius|" + bodyName,
                $"Body '{bodyName}' has no live body and no stock radius: " +
                $"distances on it are measured with {UnknownBodyRadiusMeters.ToString("F0", CultureInfo.InvariantCulture)} m",
                60.0);
            return UnknownBodyRadiusMeters;
        }

        /// <summary>
        /// Merges all recordings in the tree. For each recording, resolves overlapping
        /// TrackSections by source priority and merges PartEvents with deduplication.
        /// Returns a dictionary mapping recordingId to a clean merged Recording.
        /// A recording in <paramref name="keepUnchangedIds"/> (one the commit carries as it is
        /// committed) is skipped before anything touches it, so it gets no checkpoint sections,
        /// no dirty mark and no entry in the result; with no ids every recording is merged.
        /// </summary>
        internal static Dictionary<string, Recording> MergeTree(
            RecordingTree tree, ICollection<string> keepUnchangedIds = null)
        {
            var ic = CultureInfo.InvariantCulture;
            var result = new Dictionary<string, Recording>();

            if (tree == null)
            {
                ParsekLog.Warn(Tag, "MergeTree: null tree, returning empty result");
                return result;
            }

            if (tree.Recordings.Count == 0)
            {
                ParsekLog.Info(Tag, "MergeTree: tree has no recordings, returning empty result");
                return result;
            }

            ParsekLog.Info(Tag,
                $"MergeTree: starting merge for tree='{tree.TreeName}' recordings={tree.Recordings.Count}");

            int keptUnchanged = 0;
            foreach (var kvp in tree.Recordings)
            {
                string recId = kvp.Key;
                Recording srcRec = kvp.Value;

                if (keepUnchangedIds != null && recId != null && keepUnchangedIds.Contains(recId))
                {
                    keptUnchanged++;
                    continue;
                }

                RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    srcRec,
                    markDirty: true,
                    context: "SessionMerger.MergeTree");
                int inputSectionCount = srcRec.TrackSections != null ? srcRec.TrackSections.Count : 0;

                // Resolve overlapping TrackSections
                int recordingFormatVersion = srcRec.RecordingFormatVersion;
                List<BoundaryDiscontinuityMeasurement> boundaryMeasurements;
                List<TrackSection> mergedSections = ResolveOverlaps(
                    srcRec.TrackSections ?? new List<TrackSection>(),
                    recordingFormatVersion,
                    out boundaryMeasurements);
                int healedUnrecordedGaps = HealBackgroundActiveUnrecordedGapBoundaries(
                    recId, srcRec.VesselName, mergedSections, recordingFormatVersion,
                    out List<TrackSection> preHealMergedSections);
                if (healedUnrecordedGaps > 0)
                    boundaryMeasurements =
                        RecomputeBoundaryDiscontinuities(mergedSections, recordingFormatVersion);
                // Flat samples before the first section that no section carries (a save
                // wrote them while the background recorder still held their sections) are
                // kept as their own section when their frame is unambiguous.
                if (TryRecoverFlatHeadSection(recId, srcRec, mergedSections, preHealMergedSections))
                    boundaryMeasurements =
                        RecomputeBoundaryDiscontinuities(mergedSections, recordingFormatVersion);

                // Merge PartEvents (source recording may only have one list, just deduplicate+sort)
                List<PartEvent> mergedEvents = MergePartEvents(
                    srcRec.PartEvents ?? new List<PartEvent>(),
                    new List<PartEvent>());

                // Build merged Recording
                var merged = new Recording();
                merged.RecordingId = srcRec.RecordingId;
                merged.CopyVesselNamesFrom(srcRec);
                merged.TreeId = srcRec.TreeId;
                merged.VesselPersistentId = srcRec.VesselPersistentId;
                merged.RecordedVesselGuid = srcRec.RecordedVesselGuid; // merged recording keeps the source launch
                merged.RecordingFormatVersion = srcRec.RecordingFormatVersion;
                merged.TrackSections = mergedSections;
                merged.PartEvents = mergedEvents;

                SyncMergedFlatTrajectory(
                    srcRec,
                    merged,
                    preHealMergedSections,
                    healedUnrecordedGaps,
                    out string flatSyncMode);

                // Copy SegmentEvents
                if (srcRec.SegmentEvents != null)
                    merged.SegmentEvents = new List<SegmentEvent>(srcRec.SegmentEvents);

                // Copy terminal/linkage state
                merged.TerminalStateValue = srcRec.TerminalStateValue;
                merged.TerminalPredicted = srcRec.TerminalPredicted;
                merged.TerminalRemnantSurvives = srcRec.TerminalRemnantSurvives;
                merged.QuietDestroyedEnd = srcRec.QuietDestroyedEnd;
                merged.ExplodedAtEnd = srcRec.ExplodedAtEnd;
                merged.GroundScanEndOrbit = srcRec.GroundScanEndOrbit;
                merged.RecoveredCrewNames = srcRec.RecoveredCrewNames != null
                    ? new List<string>(srcRec.RecoveredCrewNames)
                    : null;
                merged.StockHeldVesselUT = srcRec.StockHeldVesselUT;
                merged.MergedAwayUT = srcRec.MergedAwayUT;
                merged.GroundScienceClusterNode = srcRec.GroundScienceClusterNode?.CreateCopy();
                merged.ParentBranchPointId = srcRec.ParentBranchPointId;
                merged.ChildBranchPointId = srcRec.ChildBranchPointId;
                merged.ExplicitStartUT = srcRec.ExplicitStartUT;
                merged.ExplicitEndUT = srcRec.ExplicitEndUT;
                if (srcRec.Controllers != null)
                    merged.Controllers = new List<ControllerInfo>(srcRec.Controllers);
                merged.IsDebris = srcRec.IsDebris;
                merged.UndockedHalf = srcRec.UndockedHalf;
                // PR 3b: propagate the debris parent-anchor contract through merges.
                merged.ParentAnchorRecordingId = srcRec.ParentAnchorRecordingId;

                // Location context (Phase 10)
                merged.StartBodyName = srcRec.StartBodyName;
                merged.StartBiome = srcRec.StartBiome;
                merged.StartSituation = srcRec.StartSituation;
                merged.EndBiome = srcRec.EndBiome;
                merged.LaunchSiteName = srcRec.LaunchSiteName;

                result[recId] = merged;

                LogMergeDiagnostics(recId, srcRec.VesselName, inputSectionCount,
                    srcRec.TrackSections ?? new List<TrackSection>(), mergedSections,
                    recordingFormatVersion, boundaryMeasurements);
                ParsekLog.Verbose(Tag,
                    $"MergeTree: recording='{recId}' flatSync={flatSyncMode}");
            }

            ParsekLog.Info(Tag,
                $"MergeTree: completed merge for tree='{tree.TreeName}' merged={result.Count} recordings" +
                (keptUnchanged > 0
                    ? $" keptUnchanged={keptUnchanged.ToString(ic)} (committed rows the commit keeps as they are; not merged or marked dirty)"
                    : ""));

            return result;
        }

        private static bool SyncMergedFlatTrajectory(
            Recording source,
            Recording target,
            List<TrackSection> preHealMergedSections,
            int healedUnrecordedGaps,
            out string flatSyncMode)
        {
            const bool allowRelativeSections = true;
            flatSyncMode = "track-sections-fallback";

            // Preserve newer flat tail data when the resolved TrackSections are only a
            // prefix of the source flat trajectory (e.g. board/merge appended points after
            // the last flushed sparse section). Otherwise prefer the resolved sections and
            // rebuild the flat lists from them.
            bool flatTailExtendsResolvedSections =
                TrajectoryTextSidecarCodec.FlatTrajectoryExtendsTrackSectionPayload(
                    source, target.TrackSections, allowRelativeSections);

            if (!flatTailExtendsResolvedSections)
            {
                if (healedUnrecordedGaps > 0
                    && preHealMergedSections != null
                    && TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSectionsPreservingFlatTail(
                        target, source, preHealMergedSections, allowRelativeSections))
                {
                    flatSyncMode = "healed-track-sections-preserved-flat-tail";
                    return true;
                }

                if (TrySyncFlatTrajectoryPreservingPredictedOrbitTail(
                        source,
                        target,
                        allowRelativeSections,
                        out int preservedOrbitTailCount))
                {
                    flatSyncMode = "track-sections-preserved-predicted-orbit-tail:" + preservedOrbitTailCount;
                    return true;
                }

                if (TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                        target, allowRelativeSections))
                {
                    flatSyncMode = "track-sections";
                    return true;
                }
            }

            bool copiedFlatTrajectory = false;
            if (source.Points != null && source.Points.Count > 0)
            {
                target.Points = new List<TrajectoryPoint>(source.Points);
                copiedFlatTrajectory = true;
            }

            if (source.OrbitSegments != null && source.OrbitSegments.Count > 0)
            {
                target.OrbitSegments = new List<OrbitSegment>(source.OrbitSegments);
                copiedFlatTrajectory = true;
            }

            if (copiedFlatTrajectory)
            {
                flatSyncMode = flatTailExtendsResolvedSections
                    ? "preserved-flat-copy"
                    : "track-sections-fallback";
                return false;
            }

            bool rebuiltFlatTrajectory =
                TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                    target, allowRelativeSections);
            flatSyncMode = rebuiltFlatTrajectory
                ? "track-sections"
                : "track-sections-fallback";
            return rebuiltFlatTrajectory;
        }

        /// <summary>
        /// Rebuilds section-owned flat points while preserving a finalizer-authored
        /// predicted orbit suffix that lives only in the source flat orbit list.
        /// </summary>
        private static bool TrySyncFlatTrajectoryPreservingPredictedOrbitTail(
            Recording source,
            Recording target,
            bool allowRelativeSections,
            out int preservedOrbitTailCount)
        {
            preservedOrbitTailCount = 0;
            if (source == null
                || target == null
                || source.OrbitSegments == null
                || source.OrbitSegments.Count == 0
                || !TrajectoryTextSidecarCodec.HasCompleteTrackSectionPayloadForFlatSync(
                    target.TrackSections, allowRelativeSections))
            {
                return false;
            }

            if (!TryGetMaxTrackSectionEndUT(target.TrackSections, out double sectionEndUT))
                return false;

            var rebuiltPoints = new List<TrajectoryPoint>();
            TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(target.TrackSections, rebuiltPoints);

            var rebuiltOrbitSegments = new List<OrbitSegment>();
            TrajectoryTextSidecarCodec.RebuildOrbitSegmentsFromTrackSections(
                target.TrackSections, rebuiltOrbitSegments);

            // Align the predicted-tail floor with the resolved payload that we are about
            // to write to target.Points / target.OrbitSegments — the END of the rebuilt
            // payload is the playback hand-off bound (GhostPlaybackEngine.
            // TryFindOrbitTailPlaybackSegment reads Points[Points.Count - 1].ut). Using
            // source.Points.Last().ut here would let a stale or truncated source list
            // lower the floor below the resolved payload end and silently accept a
            // predicted segment anchored at a stale orbital state. Using just
            // maxTrackSectionEndUT (the previous bound) is stricter than playback needs
            // and drops legitimate reseeded suffixes when the trailing section endUT
            // extends past its last frame UT (post-recording settle tail). The rebuilt
            // payload's last point UT / last orbit-segment endUT is exactly what playback
            // will hand off from, so it is the right floor here. When neither rebuilt
            // surface yields a UT (defensive: shouldn't happen given the
            // HasCompleteTrackSectionPayloadForFlatSync gate above), fall back to
            // sectionEndUT.
            double rebuiltLastPointUT = rebuiltPoints.Count > 0
                ? rebuiltPoints[rebuiltPoints.Count - 1].ut
                : double.NegativeInfinity;
            double rebuiltLastOrbitEndUT = rebuiltOrbitSegments.Count > 0
                ? rebuiltOrbitSegments[rebuiltOrbitSegments.Count - 1].endUT
                : double.NegativeInfinity;
            double predictedTailFloorUT;
            if (rebuiltLastPointUT > double.NegativeInfinity
                || rebuiltLastOrbitEndUT > double.NegativeInfinity)
            {
                predictedTailFloorUT = Math.Max(rebuiltLastPointUT, rebuiltLastOrbitEndUT);
            }
            else
            {
                predictedTailFloorUT = sectionEndUT;
            }

            int suffixStart = FindPredictedOrbitTailStart(
                source.OrbitSegments, rebuiltOrbitSegments, predictedTailFloorUT);
            if (suffixStart < 0)
                return false;

            var mergedOrbitSegments = new List<OrbitSegment>(rebuiltOrbitSegments);
            for (int i = suffixStart; i < source.OrbitSegments.Count; i++)
            {
                OrbitSegment segment = source.OrbitSegments[i];
                if (mergedOrbitSegments.Count > 0
                    && OrbitSegmentNearlyEquals(
                        mergedOrbitSegments[mergedOrbitSegments.Count - 1],
                        segment))
                {
                    continue;
                }

                mergedOrbitSegments.Add(segment);
                preservedOrbitTailCount++;
            }

            if (preservedOrbitTailCount == 0)
                return false;

            target.Points = rebuiltPoints;
            target.OrbitSegments = mergedOrbitSegments;
            target.CachedStats = null;
            target.CachedStatsPointCount = 0;
            return true;
        }

        /// <summary>
        /// Returns the latest section end UT. The caller uses the result as the
        /// earliest safe start for any preserved predicted orbit suffix.
        /// </summary>
        private static bool TryGetMaxTrackSectionEndUT(
            List<TrackSection> sections,
            out double maxEndUT)
        {
            maxEndUT = double.NegativeInfinity;
            if (sections == null || sections.Count == 0)
                return false;

            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i].endUT > maxEndUT)
                    maxEndUT = sections[i].endUT;
            }

            return true;
        }

        /// <summary>
        /// Locates the first source orbit segment that can be appended as a
        /// predicted finalizer tail after the resolved track-section payload.
        /// </summary>
        private static int FindPredictedOrbitTailStart(
            List<OrbitSegment> sourceOrbitSegments,
            List<OrbitSegment> rebuiltOrbitSegments,
            double minStartUT)
        {
            if (sourceOrbitSegments == null
                || rebuiltOrbitSegments == null
                || sourceOrbitSegments.Count <= rebuiltOrbitSegments.Count)
            {
                return -1;
            }

            int start;
            if (rebuiltOrbitSegments.Count > 0)
            {
                int sourceIndex = 0;
                int lastMatchedSourceIndex = -1;
                for (int i = 0; i < rebuiltOrbitSegments.Count; i++)
                {
                    OrbitSegment rebuilt = rebuiltOrbitSegments[i];
                    bool matched = false;
                    while (sourceIndex < sourceOrbitSegments.Count)
                    {
                        OrbitSegment source = sourceOrbitSegments[sourceIndex];
                        if (OrbitSegmentCoversEquivalentResolvedSegment(source, rebuilt))
                        {
                            matched = true;
                            lastMatchedSourceIndex = sourceIndex;
                            if (source.endUT <= rebuilt.endUT + OrbitUtTolerance)
                                sourceIndex++;
                            break;
                        }

                        if (source.endUT <= rebuilt.startUT + OrbitUtTolerance)
                        {
                            sourceIndex++;
                            continue;
                        }

                        return -1;
                    }

                    if (!matched)
                        return -1;
                }

                start = lastMatchedSourceIndex + 1;
                while (start < sourceOrbitSegments.Count
                    && !sourceOrbitSegments[start].isPredicted
                    && sourceOrbitSegments[start].endUT <= minStartUT + OrbitUtTolerance)
                {
                    start++;
                }
            }
            else
            {
                start = -1;
                for (int i = 0; i < sourceOrbitSegments.Count; i++)
                {
                    if (StartsAtOrAfter(sourceOrbitSegments[i].startUT, minStartUT))
                    {
                        start = i;
                        break;
                    }
                }
            }

            if (start < 0 || start >= sourceOrbitSegments.Count)
                return -1;
            if (!StartsAtOrAfter(sourceOrbitSegments[start].startUT, minStartUT))
                return -1;

            double previousStartUT = start > 0
                ? sourceOrbitSegments[start - 1].startUT
                : double.NegativeInfinity;
            for (int i = start; i < sourceOrbitSegments.Count; i++)
            {
                OrbitSegment segment = sourceOrbitSegments[i];
                if (!segment.isPredicted)
                    return -1;
                if (StartsBefore(segment.startUT, previousStartUT))
                    return -1;
                previousStartUT = segment.startUT;
            }

            return start;
        }

        private static bool OrbitSegmentCoversEquivalentResolvedSegment(
            OrbitSegment source,
            OrbitSegment rebuilt)
        {
            return source.startUT <= rebuilt.startUT + OrbitUtTolerance
                && source.endUT + OrbitUtTolerance >= rebuilt.endUT
                && FieldNearlyEqual(source.inclination, rebuilt.inclination, OrbitScalarTolerance)
                && FieldNearlyEqual(source.eccentricity, rebuilt.eccentricity, OrbitScalarTolerance)
                && FieldNearlyEqual(source.semiMajorAxis, rebuilt.semiMajorAxis, OrbitDistanceTolerance)
                && FieldNearlyEqual(source.longitudeOfAscendingNode, rebuilt.longitudeOfAscendingNode, OrbitScalarTolerance)
                && FieldNearlyEqual(source.argumentOfPeriapsis, rebuilt.argumentOfPeriapsis, OrbitScalarTolerance)
                && FieldNearlyEqual(source.meanAnomalyAtEpoch, rebuilt.meanAnomalyAtEpoch, OrbitScalarTolerance)
                && FieldNearlyEqual(source.epoch, rebuilt.epoch, OrbitUtTolerance)
                && source.bodyName == rebuilt.bodyName
                && source.isPredicted == rebuilt.isPredicted
                && FieldNearlyEqual(source.orbitalFrameRotation.x, rebuilt.orbitalFrameRotation.x, OrbitVectorTolerance)
                && FieldNearlyEqual(source.orbitalFrameRotation.y, rebuilt.orbitalFrameRotation.y, OrbitVectorTolerance)
                && FieldNearlyEqual(source.orbitalFrameRotation.z, rebuilt.orbitalFrameRotation.z, OrbitVectorTolerance)
                && FieldNearlyEqual(source.orbitalFrameRotation.w, rebuilt.orbitalFrameRotation.w, OrbitVectorTolerance)
                && FieldNearlyEqual(source.angularVelocity.x, rebuilt.angularVelocity.x, OrbitVectorTolerance)
                && FieldNearlyEqual(source.angularVelocity.y, rebuilt.angularVelocity.y, OrbitVectorTolerance)
                && FieldNearlyEqual(source.angularVelocity.z, rebuilt.angularVelocity.z, OrbitVectorTolerance);
        }

        private static bool StartsAtOrAfter(double candidateStartUT, double minStartUT)
        {
            return candidateStartUT + OrbitUtTolerance >= minStartUT;
        }

        private static bool StartsBefore(double candidateStartUT, double previousStartUT)
        {
            return candidateStartUT + OrbitUtTolerance < previousStartUT;
        }

        private static bool OrbitSegmentNearlyEquals(OrbitSegment a, OrbitSegment b)
        {
            return FieldNearlyEqual(a.startUT, b.startUT, OrbitUtTolerance)
                && FieldNearlyEqual(a.endUT, b.endUT, OrbitUtTolerance)
                && FieldNearlyEqual(a.inclination, b.inclination, OrbitScalarTolerance)
                && FieldNearlyEqual(a.eccentricity, b.eccentricity, OrbitScalarTolerance)
                && FieldNearlyEqual(a.semiMajorAxis, b.semiMajorAxis, OrbitDistanceTolerance)
                && FieldNearlyEqual(a.longitudeOfAscendingNode, b.longitudeOfAscendingNode, OrbitScalarTolerance)
                && FieldNearlyEqual(a.argumentOfPeriapsis, b.argumentOfPeriapsis, OrbitScalarTolerance)
                && FieldNearlyEqual(a.meanAnomalyAtEpoch, b.meanAnomalyAtEpoch, OrbitScalarTolerance)
                && FieldNearlyEqual(a.epoch, b.epoch, OrbitUtTolerance)
                && a.bodyName == b.bodyName
                && a.isPredicted == b.isPredicted
                && FieldNearlyEqual(a.orbitalFrameRotation.x, b.orbitalFrameRotation.x, OrbitVectorTolerance)
                && FieldNearlyEqual(a.orbitalFrameRotation.y, b.orbitalFrameRotation.y, OrbitVectorTolerance)
                && FieldNearlyEqual(a.orbitalFrameRotation.z, b.orbitalFrameRotation.z, OrbitVectorTolerance)
                && FieldNearlyEqual(a.orbitalFrameRotation.w, b.orbitalFrameRotation.w, OrbitVectorTolerance)
                && FieldNearlyEqual(a.angularVelocity.x, b.angularVelocity.x, OrbitVectorTolerance)
                && FieldNearlyEqual(a.angularVelocity.y, b.angularVelocity.y, OrbitVectorTolerance)
                && FieldNearlyEqual(a.angularVelocity.z, b.angularVelocity.z, OrbitVectorTolerance);
        }

        // Structural-equality comparison for orbit-segment fields: two NaNs (and two equal
        // infinities) compare equal. Parabolic/degenerate orbits store semiMajorAxis = NaN,
        // and Math.Abs(NaN - NaN) <= tol is false, so a raw NearlyEqual makes such a segment
        // never equal itself — defeating the predicted-tail duplicate suppression here, the
        // same defect that drove the checkpoint-bridge explosion.
        private static bool FieldNearlyEqual(double a, double b, double tolerance)
        {
            if (double.IsNaN(a) || double.IsNaN(b))
                return double.IsNaN(a) && double.IsNaN(b);
            if (a == b)
                return true;
            return Math.Abs(a - b) <= tolerance;
        }

        /// <summary>
        /// Logs diagnostics for a single recording's merge result: section counts by source,
        /// overlaps resolved, and boundary discontinuity warnings.
        /// </summary>
        private static void LogMergeDiagnostics(
            string recId, string vesselName, int inputSectionCount,
            List<TrackSection> inputSections, List<TrackSection> mergedSections,
            int recordingFormatVersion,
            List<BoundaryDiscontinuityMeasurement> boundaryMeasurements)
        {
            var ic = CultureInfo.InvariantCulture;

            int outputSectionCount = mergedSections.Count;
            int overlapsResolved = inputSectionCount > outputSectionCount
                ? inputSectionCount - outputSectionCount : 0;
            int overlapCount = CountOverlapsResolved(inputSections, mergedSections);

            int activeCount = 0, bgCount = 0, cpCount = 0;
            for (int i = 0; i < mergedSections.Count; i++)
            {
                switch (mergedSections[i].source)
                {
                    case TrackSectionSource.Active: activeCount++; break;
                    case TrackSectionSource.Background: bgCount++; break;
                    case TrackSectionSource.Checkpoint: cpCount++; break;
                }
            }

            ParsekLog.Info(Tag,
                $"MergeTree: vessel='{vesselName}' id={recId} " +
                $"inputSections={inputSectionCount} outputSections={outputSectionCount} " +
                $"overlapsResolved={overlapCount} " +
                $"active={activeCount} background={bgCount} checkpoint={cpCount}");

            // Log discontinuity warnings (#449: include time-gap classification so the
            // root cause is visible at-a-glance instead of needing log-archaeology).
            for (int i = 0; i < mergedSections.Count; i++)
            {
                BoundaryDiscontinuityMeasurement measurement =
                    GetBoundaryMeasurement(
                        mergedSections, boundaryMeasurements, i, recordingFormatVersion);
                if (i > 0 && !string.IsNullOrEmpty(measurement.SkipReason))
                {
                    string prevRef = mergedSections[i - 1].referenceFrame.ToString();
                    string prevSrc = mergedSections[i - 1].source.ToString();
                    ParsekLog.Verbose(Tag,
                        $"MergeTree: boundary discontinuity skipped at section[{i}] " +
                        $"ut={mergedSections[i].startUT.ToString("F2", ic)} " +
                        $"vessel='{vesselName}' recId={recId} " +
                        $"prevRef={prevRef} nextRef={mergedSections[i].referenceFrame} " +
                        $"prevSrc={prevSrc} nextSrc={mergedSections[i].source} " +
                        $"branch={measurement.Branch} reason={measurement.SkipReason} " +
                        $"prevPoint={measurement.PrevPointSource} nextPoint={measurement.NextPointSource}");
                }

                float disc = measurement.Meters;
                if (disc > 1.0f)
                {
                    string prevRef = i > 0 ? mergedSections[i - 1].referenceFrame.ToString() : "?";
                    string prevSrc = i > 0 ? mergedSections[i - 1].source.ToString() : "?";
                    bool saveLoadTeleport = i > 0
                        && LooksLikeSaveLoadTeleportBoundary(
                            inputSections,
                            mergedSections[i - 1],
                            mergedSections[i]);
                    // The body-fixed speed explains only a jump measured body-fixed; an
                    // anchor-local jump is motion relative to the anchor.
                    double bodyFixedSpeed = double.NaN;
                    if (i > 0 && IsBodyFixedMeasurementBranch(measurement.Branch))
                        TryEstimateBodyFixedSpeed(
                            mergedSections[i - 1], mergedSections[i], out bodyFixedSpeed);
                    ClassifyBoundaryDiscontinuity(
                        i > 0 ? mergedSections[i - 1] : default(TrackSection),
                        mergedSections[i],
                        i > 0,
                        disc,
                        saveLoadTeleport,
                        bodyFixedSpeed,
                        out double dt, out double expectedM, out string cause);
                    double logDt = SanitizeMeasurementDt(dt);
                    string ratio = FormatBoundaryDiscontinuityRatio(disc, expectedM);
                    string discontinuityLine =
                        $"MergeTree: boundary discontinuity={disc.ToString("F2", ic)}m " +
                        $"at section[{i}] ut={mergedSections[i].startUT.ToString("F2", ic)} " +
                        $"vessel='{vesselName}' " +
                        $"prevRef={prevRef} nextRef={mergedSections[i].referenceFrame} " +
                        $"prevSrc={prevSrc} nextSrc={mergedSections[i].source} " +
                        $"dt={logDt.ToString("F2", ic)}s " +
                        $"expectedFromVel={expectedM.ToString("F2", ic)}m " +
                        $"ratio={ratio} " +
                        $"bodyFixedSpeed={(IsFinite(bodyFixedSpeed) ? bodyFixedSpeed.ToString("F1", ic) : "n/a")}m/s " +
                        $"cause={cause}";
                    if (IsDesignedBoundaryDiscontinuityCause(cause))
                        ParsekLog.Info(Tag, discontinuityLine);
                    else
                        ParsekLog.Warn(Tag, discontinuityLine);
                }
            }
        }

        /// <summary>
        /// True for a boundary discontinuity cause that is a designed condition, logged at Info:
        /// <c>adjacent-samples</c>, a sub-tick boundary whose jump the previous tail velocity
        /// times dt explains (two consecutive samples of a moving vessel), and
        /// <c>unrecorded-gap</c>, a jump the previous tail velocity times the unsampled time
        /// explains (the vessel moved while nothing sampled it, e.g. the short gap a parent-
        /// anchored debris tail clamp leaves before its next section). Every other cause
        /// (<c>frame-mismatch</c>, <c>sample-skip</c>, <c>save-load-teleport</c>,
        /// <c>invalid-data</c>, a missing side) points at a defect and stays a Warn. Pure.
        /// </summary>
        internal static bool IsDesignedBoundaryDiscontinuityCause(string cause)
        {
            return string.Equals(cause, "unrecorded-gap", StringComparison.Ordinal)
                || string.Equals(cause, "adjacent-samples", StringComparison.Ordinal);
        }

        // Bound for "adjacent-samples": the jump may exceed the tail velocity times dt by
        // 25 percent (the velocity sample is one tick stale) plus one metre of noise.
        internal const double AdjacentSamplesVelocityMargin = 1.25;
        internal const double AdjacentSamplesFloorMeters = 1.0;

        /// <summary>
        /// Classifies a boundary discontinuity using the time gap and the previous section's
        /// last-frame velocity (#449). Output buckets:
        /// <list type="bullet">
        ///   <item><c>adjacent-samples</c> - gap under 0.05s and the jump is within
        ///   1.25 x <c>|prev.velocity| x dt</c> + 1 m: two consecutive samples of a moving
        ///   vessel, a designed seam (logged at Info, never healed).</item>
        ///   <item><c>frame-mismatch</c> - gap under 0.05s and the jump exceeds that bound;
        ///   points at an interpolation/source-frame bug.</item>
        ///   <item><c>unrecorded-gap</c> — discontinuity is consistent with
        ///   <c>|prev.velocity| × dt</c> (with a tolerance margin); points at a legitimate
        ///   pause-and-resume span (quickload-resume, scene-reload, frame-budget spike) that
        ///   the recorder couldn't sample through.</item>
        ///   <item><c>save-load-teleport</c> — overlap resolution exposed a boundary where
        ///   active data from the pre-load future was glued to resumed post-load data.</item>
        ///   <item><c>sample-skip</c> — discontinuity exceeds the velocity-implied gap;
        ///   points at a dropped-sample / drift bug or a source-tag mismatch.</item>
        ///   <item><c>invalid-data</c> — boundary UTs, measured discontinuity, or the
        ///   previous tail velocity are non-finite, so the classifier refuses to
        ///   downgrade the warning to a benign gap.</item>
        /// </list>
        /// Pure helper so unit tests can verify the classification independently of logging.
        /// </summary>
        internal static void ClassifyBoundaryDiscontinuity(
            TrackSection prev, TrackSection next, bool hasPrev, float discMeters,
            out double dtSeconds, out double expectedMeters, out string cause)
        {
            ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev, discMeters,
                looksLikeSaveLoadTeleport: false,
                out dtSeconds, out expectedMeters, out cause);
        }

        internal static void ClassifyBoundaryDiscontinuity(
            TrackSection prev, TrackSection next, bool hasPrev, float discMeters,
            bool looksLikeSaveLoadTeleport,
            out double dtSeconds, out double expectedMeters, out string cause)
        {
            ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev, discMeters, looksLikeSaveLoadTeleport,
                bodyFixedSpeedMps: double.NaN,
                out dtSeconds, out expectedMeters, out cause);
        }

        /// <summary>
        /// Same classification, with the vessel's body-fixed speed measured from its own
        /// samples (<see cref="TryEstimateBodyFixedSpeed"/>) as a second explanation of the
        /// jump. The jump is measured in body-fixed lat / lon / alt, while a point's
        /// velocity is KSP's world-frame velocity, which is inertial above the body's
        /// inverse-rotation altitude (100 km on Kerbin): there the body-fixed motion is
        /// the inertial velocity minus the frame's rotation, about 3 km/s at 10000 km on
        /// Kerbin against a 330 m/s orbital velocity, so the velocity alone reads a moving
        /// vessel as a jump (todo EVA-HANDOFF-BOUNDARY-JUMP). The expected distance is the
        /// larger of the two speeds times dt. NaN = no body-fixed speed known, which is the
        /// velocity-only classification the unrecorded-gap heal uses. Pure.
        /// </summary>
        internal static void ClassifyBoundaryDiscontinuity(
            TrackSection prev, TrackSection next, bool hasPrev, float discMeters,
            bool looksLikeSaveLoadTeleport, double bodyFixedSpeedMps,
            out double dtSeconds, out double expectedMeters, out string cause)
        {
            dtSeconds = 0.0;
            expectedMeters = 0.0;
            cause = "no-prev";

            if (!hasPrev) return;
            if (prev.frames == null || prev.frames.Count == 0)
            {
                cause = "prev-no-frames";
                return;
            }
            if (next.frames == null || next.frames.Count == 0)
            {
                cause = "next-no-frames";
                return;
            }

            TrajectoryPoint lastPrev = prev.frames[prev.frames.Count - 1];
            TrajectoryPoint firstNext = next.frames[0];

            dtSeconds = firstNext.ut - lastPrev.ut;
            if (!IsFinite(dtSeconds)
                || !IsFinite(discMeters)
                || !IsFiniteVector3(lastPrev.velocity))
            {
                expectedMeters = double.NaN;
                cause = "invalid-data";
                return;
            }

            // Magnitude of the recorded velocity at the prior section's tail. The
            // velocity field stores playback velocity captured from KSP — surface or
            // orbital depending on situation, but its magnitude is a reasonable
            // upper-bound on how far the vessel could have moved during dt.
            double vMag = Math.Sqrt(
                (double)lastPrev.velocity.x * lastPrev.velocity.x +
                (double)lastPrev.velocity.y * lastPrev.velocity.y +
                (double)lastPrev.velocity.z * lastPrev.velocity.z);
            if (IsFinite(bodyFixedSpeedMps) && bodyFixedSpeedMps > vMag)
                vMag = bodyFixedSpeedMps;
            double dtAbs = Math.Abs(dtSeconds);
            expectedMeters = vMag * dtAbs;

            // 5m floor + 2x margin: the velocity sample is one tick stale, the next
            // section's first sample is one tick ahead, and KSP physics can change
            // velocity between them. The floor swallows pure quantization noise.
            double tolerance = expectedMeters * 2.0 + 5.0;

            if (dtAbs < 0.05)
            {
                // A sub-tick gap whose jump the tail velocity explains is two adjacent
                // samples of a moving vessel (one physics tick at 1000 m/s is 20 m), not
                // a frame bug. A real frame bug jumps kilometres, far past this bound.
                double adjacentTolerance = expectedMeters * AdjacentSamplesVelocityMargin
                    + AdjacentSamplesFloorMeters;
                cause = (double)discMeters <= adjacentTolerance
                    ? "adjacent-samples"
                    : "frame-mismatch";
            }
            else if ((double)discMeters <= tolerance)
                cause = "unrecorded-gap";
            else if (looksLikeSaveLoadTeleport)
                cause = "save-load-teleport";
            else
                cause = "sample-skip";
        }

        // Two samples closer than this in UT carry no usable speed (a duplicate-UT pair
        // at a section seam); two further apart than this span more than one sampling
        // interval and would average over a burn.
        internal const double BodyFixedSpeedMinDtSeconds = 1e-4;
        internal const double BodyFixedSpeedMaxDtSeconds = 1.0;

        /// <summary>
        /// The vessel's body-fixed speed at a boundary, read from its own samples: the last
        /// two body-fixed samples of <paramref name="prev"/> and the first two of
        /// <paramref name="next"/> (an Absolute section's frames, a Relative section's
        /// body-fixed shadow), each pair on one body, finite and between
        /// <see cref="BodyFixedSpeedMinDtSeconds"/> and <see cref="BodyFixedSpeedMaxDtSeconds"/>
        /// apart; the larger of the two readings. False when neither side has such a pair.
        /// Pure.
        /// </summary>
        internal static bool TryEstimateBodyFixedSpeed(
            TrackSection prev, TrackSection next, out double speedMps)
        {
            speedMps = double.NaN;
            bool found = false;
            double best = 0.0;
            if (TryBodyFixedSpeedFromSection(prev, fromEnd: true, out double prevSpeed))
            {
                best = prevSpeed;
                found = true;
            }
            if (TryBodyFixedSpeedFromSection(next, fromEnd: false, out double nextSpeed)
                && (!found || nextSpeed > best))
            {
                best = nextSpeed;
                found = true;
            }
            if (found)
                speedMps = best;
            return found;
        }

        private static bool TryBodyFixedSpeedFromSection(
            TrackSection section, bool fromEnd, out double speedMps)
        {
            speedMps = double.NaN;
            List<TrajectoryPoint> points;
            if (section.referenceFrame == ReferenceFrame.Absolute)
                points = section.frames;
            else if (section.referenceFrame == ReferenceFrame.Relative)
                points = section.bodyFixedFrames;
            else
                return false;
            if (points == null || points.Count < 2)
                return false;

            int anchor = fromEnd ? points.Count - 1 : 0;
            int step = fromEnd ? -1 : 1;
            TrajectoryPoint a = points[anchor];
            if (!IsFinite(a.ut))
                return false;
            for (int i = anchor + step; i >= 0 && i < points.Count; i += step)
            {
                TrajectoryPoint b = points[i];
                if (!IsFinite(b.ut))
                    return false;
                double dt = Math.Abs(a.ut - b.ut);
                if (dt < BodyFixedSpeedMinDtSeconds)
                    continue;
                if (dt > BodyFixedSpeedMaxDtSeconds)
                    return false;
                double dist = BodyFixedDistanceMeters(a, b);
                if (!IsFinite(dist))
                    return false;
                speedMps = dist / dt;
                return true;
            }
            return false;
        }

        /// <summary>True for the measurement branches that read a jump in body-fixed
        /// lat / lon / alt (<c>absolute</c>, <c>body-fixed-primary</c>). Pure.</summary>
        internal static bool IsBodyFixedMeasurementBranch(string branch)
        {
            return string.Equals(branch, "absolute", StringComparison.Ordinal)
                || string.Equals(branch, "body-fixed-primary", StringComparison.Ordinal);
        }

        // The same body-fixed distance MeasureBodyFixedBoundary measures a jump with, with
        // the longitude step wrapped across +/-180; NaN for points on two bodies or with a
        // non-finite coordinate.
        internal static double BodyFixedDistanceMeters(TrajectoryPoint a, TrajectoryPoint b)
        {
            if (!string.IsNullOrEmpty(a.bodyName)
                && !string.IsNullOrEmpty(b.bodyName)
                && !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                return double.NaN;
            if (!IsFinite(a.latitude) || !IsFinite(a.longitude) || !IsFinite(a.altitude)
                || !IsFinite(b.latitude) || !IsFinite(b.longitude) || !IsFinite(b.altitude))
                return double.NaN;
            double dAlt = b.altitude - a.altitude;
            double bodyRadius = GetBodyRadius(a.bodyName);
            double dLat = (b.latitude - a.latitude) * Math.PI / 180.0;
            double dLonDeg = b.longitude - a.longitude;
            dLonDeg -= 360.0 * Math.Round(dLonDeg / 360.0);
            double dLon = dLonDeg * Math.PI / 180.0;
            double avgLat = (b.latitude + a.latitude) * 0.5 * Math.PI / 180.0;
            double r = bodyRadius + (b.altitude + a.altitude) * 0.5;
            double dNorth = dLat * r;
            double dEast = dLon * r * Math.Cos(avgLat);
            return Math.Sqrt(dNorth * dNorth + dEast * dEast + dAlt * dAlt);
        }

        internal static bool LooksLikeSaveLoadTeleportBoundary(
            List<TrackSection> inputSections, TrackSection prev, TrackSection next)
        {
            if (inputSections == null || inputSections.Count < 2)
                return false;
            if (prev.source != TrackSectionSource.Active || next.source != TrackSectionSource.Active)
                return false;
            if (prev.referenceFrame != next.referenceFrame)
                return false;

            const double boundaryTolerance = 0.05;
            const double overlapEpsilon = 1e-3;
            double boundaryUT = next.startUT;
            bool foundTrimmedFutureTail = false;
            bool foundResumedOverlap = false;

            for (int i = 0; i < inputSections.Count; i++)
            {
                TrackSection section = inputSections[i];
                if (section.source != TrackSectionSource.Active
                    || section.referenceFrame != prev.referenceFrame)
                    continue;

                if (section.startUT < boundaryUT - overlapEpsilon
                    && Math.Abs(section.endUT - boundaryUT) <= boundaryTolerance)
                {
                    foundTrimmedFutureTail = true;
                }

                if (section.startUT < boundaryUT - overlapEpsilon
                    && section.endUT > boundaryUT + overlapEpsilon)
                {
                    foundResumedOverlap = true;
                }
            }

            return foundTrimmedFutureTail && foundResumedOverlap;
        }

        /// <summary>
        /// Resolves overlapping TrackSections by highest-fidelity-wins priority.
        /// Active(0) > Background(1) > Checkpoint(2) — lower enum value wins.
        /// Returns non-overlapping sections sorted by startUT with boundary
        /// discontinuity computed at each junction.
        /// </summary>
        internal static List<TrackSection> ResolveOverlaps(List<TrackSection> sections)
        {
            ParsekLog.Verbose(Tag, "ResolveOverlaps: current-format wrapper used");
            return ResolveOverlaps(sections, RecordingStore.CurrentRecordingFormatVersion);
        }

        internal static List<TrackSection> ResolveOverlaps(
            List<TrackSection> sections, int recordingFormatVersion)
        {
            return ResolveOverlaps(
                sections, recordingFormatVersion,
                out List<BoundaryDiscontinuityMeasurement> _);
        }

        private static List<TrackSection> ResolveOverlaps(
            List<TrackSection> sections, int recordingFormatVersion,
            out List<BoundaryDiscontinuityMeasurement> boundaryMeasurements)
        {
            var ic = CultureInfo.InvariantCulture;
            boundaryMeasurements = new List<BoundaryDiscontinuityMeasurement>();

            if (sections == null || sections.Count == 0)
            {
                ParsekLog.Verbose(Tag, "ResolveOverlaps: empty input, returning empty list");
                return new List<TrackSection>();
            }

            // Sort by startUT, then by priority (lower source value = higher priority = first)
            var sorted = new List<TrackSection>(sections);
            sorted.SortCounted((a, b) =>
            {
                int cmp = a.startUT.CompareTo(b.startUT);
                if (cmp != 0) return cmp;
                return ((int)a.source).CompareTo((int)b.source);
            });

            var output = new List<TrackSection>();

            for (int i = 0; i < sorted.Count; i++)
            {
                TrackSection current = sorted[i];

                // Skip sections with zero or negative duration. A zero-duration section
                // whose frames continue the adjacent compatible section (the final sample
                // a stop takes after a save-seam reopen) keeps them in that section;
                // dropping them would leave the sample only in the flat list.
                if (current.endUT <= current.startUT)
                {
                    // A section of another source starting at this UT already covers the
                    // instant, and its boundary has its own measurement and heal
                    // (HealBackgroundActiveUnrecordedGapBoundaries): folding would put a
                    // second sample at the same UT on the other side of that boundary.
                    if (HasOtherSourceSectionStartingAt(sorted, i))
                    {
                        ParsekLog.Verbose(Tag,
                            $"ResolveOverlaps: skipping zero-duration section at ut={current.startUT.ToString("F2", ic)} " +
                            $"source={current.source} reason=other-source-section-starts-here");
                        continue;
                    }

                    if (TryFoldZeroDurationSectionFrames(
                            output, current,
                            out int foldTargetIndex, out int foldedFrames, out int foldedBodyFixedFrames))
                    {
                        TrackSection foldTarget = output[foldTargetIndex];
                        ParsekLog.Verbose(Tag,
                            $"ResolveOverlaps: folded zero-duration section at ut={current.startUT.ToString("F2", ic)} " +
                            $"source={current.source} ref={current.referenceFrame} into section " +
                            $"[{foldTarget.startUT.ToString("F2", ic)},{foldTarget.endUT.ToString("F2", ic)}] " +
                            $"frames=+{foldedFrames} bodyFixedFrames=+{foldedBodyFixedFrames}");
                        continue;
                    }

                    ParsekLog.Verbose(Tag,
                        $"ResolveOverlaps: skipping zero-duration section at ut={current.startUT.ToString("F2", ic)} " +
                        $"source={current.source}");
                    continue;
                }

                if (output.Count == 0)
                {
                    output.Add(current);
                    continue;
                }

                // Check against all existing output sections for overlaps
                var newOutput = new List<TrackSection>();

                for (int j = 0; j < output.Count; j++)
                {
                    TrackSection existing = output[j];

                    // No overlap: current is entirely after existing
                    if (current.startUT >= existing.endUT)
                    {
                        newOutput.Add(existing);
                        continue;
                    }

                    // No overlap: current is entirely before existing
                    if (current.endUT <= existing.startUT)
                    {
                        newOutput.Add(existing);
                        continue;
                    }

                    // Overlap detected — resolve by priority
                    bool currentWins = (int)current.source < (int)existing.source;

                    if (currentWins)
                    {
                        // Current has higher priority — trim existing around current
                        ParsekLog.Verbose(Tag,
                            $"ResolveOverlaps: {current.source} overrides {existing.source} " +
                            $"at [{current.startUT.ToString("F2", ic)},{current.endUT.ToString("F2", ic)}]");

                        // Part of existing before current
                        if (existing.startUT < current.startUT)
                        {
                            TrackSection before = existing;
                            before.endUT = current.startUT;
                            before.frames = TrimFrames(existing.frames, existing.startUT, current.startUT);
                            before.bodyFixedFrames = TrimFrames(existing.bodyFixedFrames, existing.startUT, current.startUT);
                            before.checkpoints = TrimCheckpoints(existing.checkpoints, existing.startUT, current.startUT);
                            newOutput.Add(before);
                        }

                        // Part of existing after current
                        if (existing.endUT > current.endUT)
                        {
                            TrackSection after = existing;
                            after.startUT = current.endUT;
                            after.frames = TrimFrames(existing.frames, current.endUT, existing.endUT);
                            after.bodyFixedFrames = TrimFrames(existing.bodyFixedFrames, current.endUT, existing.endUT);
                            after.checkpoints = TrimCheckpoints(existing.checkpoints, current.endUT, existing.endUT);
                            newOutput.Add(after);
                        }
                    }
                    else
                    {
                        // Existing has higher or equal priority — trim current around existing
                        newOutput.Add(existing);

                        ParsekLog.Verbose(Tag,
                            $"ResolveOverlaps: {existing.source} retains over {current.source} " +
                            $"at [{existing.startUT.ToString("F2", ic)},{existing.endUT.ToString("F2", ic)}]");

                        // Emit the portion of current BEFORE existing (if any) —
                        // this prevents losing gap portions when current spans multiple
                        // disjoint higher-priority sections.
                        if (current.startUT < existing.startUT)
                        {
                            TrackSection before = current;
                            before.endUT = existing.startUT;
                            before.frames = TrimFrames(current.frames, current.startUT, existing.startUT);
                            before.bodyFixedFrames = TrimFrames(current.bodyFixedFrames, current.startUT, existing.startUT);
                            before.checkpoints = TrimCheckpoints(current.checkpoints, current.startUT, existing.startUT);
                            if (before.endUT > before.startUT)
                                newOutput.Add(before);
                        }

                        // Trim current to only the non-overlapping portion after existing
                        if (current.endUT > existing.endUT)
                        {
                            TrackSection remainder = current;
                            remainder.startUT = existing.endUT;
                            remainder.frames = TrimFrames(current.frames, existing.endUT, current.endUT);
                            remainder.bodyFixedFrames = TrimFrames(current.bodyFixedFrames, existing.endUT, current.endUT);
                            remainder.checkpoints = TrimCheckpoints(current.checkpoints, existing.endUT, current.endUT);
                            current = remainder;
                        }
                        else
                        {
                            // Current is entirely covered by higher-priority existing
                            current.startUT = current.endUT; // Mark as consumed
                        }
                    }
                }

                output = newOutput;

                // Insert current if it still has valid duration
                if (current.endUT > current.startUT)
                {
                    // Find insertion position to maintain startUT order
                    int insertIdx = output.Count;
                    for (int k = 0; k < output.Count; k++)
                    {
                        if (output[k].startUT > current.startUT)
                        {
                            insertIdx = k;
                            break;
                        }
                    }
                    output.Insert(insertIdx, current);
                }
            }

            // Sort final output by startUT
            output.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));

            boundaryMeasurements =
                RecomputeBoundaryDiscontinuities(output, recordingFormatVersion);

            ParsekLog.Verbose(Tag,
                $"ResolveOverlaps: input={sections.Count} output={output.Count}");

            return output;
        }

        /// <summary>
        /// Moves the frames of a zero-duration Absolute / Relative section that lie after
        /// the last frame of the section it continues into that section. The target is an
        /// output section that ends where the zero-duration section starts and has the same
        /// source, reference frame, environment, anchor and frame body. Only frames inside
        /// the target's span are moved (the boundary seed, a copy of the target's last
        /// frame, is not). Relative body-fixed frames move the same way when the target
        /// carries them. Returns false, leaving the output untouched, when there is no such
        /// target or no frame to move; the caller then drops the section as before.
        /// Boundary seams keep their own contract and are never folded.
        /// </summary>
        internal static bool TryFoldZeroDurationSectionFrames(
            List<TrackSection> output,
            TrackSection zeroDuration,
            out int targetIndex,
            out int foldedFrames,
            out int foldedBodyFixedFrames)
        {
            targetIndex = -1;
            foldedFrames = 0;
            foldedBodyFixedFrames = 0;

            if (output == null
                || zeroDuration.isBoundarySeam
                || (zeroDuration.referenceFrame != ReferenceFrame.Absolute
                    && zeroDuration.referenceFrame != ReferenceFrame.Relative)
                || zeroDuration.frames == null
                || zeroDuration.frames.Count == 0)
            {
                return false;
            }

            for (int j = 0; j < output.Count; j++)
            {
                TrackSection target = output[j];
                if (target.source != zeroDuration.source
                    || target.referenceFrame != zeroDuration.referenceFrame
                    || target.environment != zeroDuration.environment
                    || target.anchorVesselId != zeroDuration.anchorVesselId
                    || !string.Equals(target.anchorRecordingId, zeroDuration.anchorRecordingId, StringComparison.Ordinal)
                    || target.isBoundarySeam
                    || target.startUT >= zeroDuration.startUT
                    || Math.Abs(target.endUT - zeroDuration.startUT) > BoundaryPointUtTolerance
                    || target.frames == null
                    || target.frames.Count == 0)
                {
                    continue;
                }

                TrajectoryPoint last = target.frames[target.frames.Count - 1];
                List<TrajectoryPoint> addFrames = CollectContinuingFrames(
                    zeroDuration.frames, last.ut, target.endUT, last.bodyName);
                if (addFrames.Count == 0)
                    return false;

                List<TrajectoryPoint> addBodyFixed = null;
                if (target.referenceFrame == ReferenceFrame.Relative
                    && target.bodyFixedFrames != null
                    && target.bodyFixedFrames.Count > 0
                    && zeroDuration.bodyFixedFrames != null)
                {
                    TrajectoryPoint lastBodyFixed = target.bodyFixedFrames[target.bodyFixedFrames.Count - 1];
                    addBodyFixed = CollectContinuingFrames(
                        zeroDuration.bodyFixedFrames, lastBodyFixed.ut, target.endUT, lastBodyFixed.bodyName);
                }

                // Copy before appending: the input sections' lists belong to the source recording.
                target.frames = new List<TrajectoryPoint>(target.frames);
                target.frames.AddRange(addFrames);
                foldedFrames = addFrames.Count;
                if (addBodyFixed != null && addBodyFixed.Count > 0)
                {
                    target.bodyFixedFrames = new List<TrajectoryPoint>(target.bodyFixedFrames);
                    target.bodyFixedFrames.AddRange(addBodyFixed);
                    foldedBodyFixedFrames = addBodyFixed.Count;
                }

                target.minAltitude = MinIgnoringNaN(target.minAltitude, zeroDuration.minAltitude);
                target.maxAltitude = MaxIgnoringNaN(target.maxAltitude, zeroDuration.maxAltitude);
                output[j] = target;
                targetIndex = j;
                return true;
            }

            return false;
        }

        /// <summary>
        /// True when a section of a different source with a positive span starts at the
        /// start UT of <c>sorted[index]</c> (within <see cref="BoundaryPointUtTolerance"/>).
        /// The list is sorted by start UT and, at equal start, by source, so such a section
        /// can sit on either side of the index; the scan stops at the first start outside
        /// the tolerance in each direction.
        /// </summary>
        internal static bool HasOtherSourceSectionStartingAt(List<TrackSection> sorted, int index)
        {
            if (sorted == null || index < 0 || index >= sorted.Count)
                return false;

            TrackSection current = sorted[index];
            for (int k = index - 1; k >= 0; k--)
            {
                if (sorted[k].startUT < current.startUT - BoundaryPointUtTolerance)
                    break;
                if (IsOtherSourceSectionStart(sorted[k], current))
                    return true;
            }

            for (int k = index + 1; k < sorted.Count; k++)
            {
                if (sorted[k].startUT > current.startUT + BoundaryPointUtTolerance)
                    break;
                if (IsOtherSourceSectionStart(sorted[k], current))
                    return true;
            }

            return false;
        }

        private static bool IsOtherSourceSectionStart(TrackSection candidate, TrackSection zeroDuration)
        {
            return candidate.source != zeroDuration.source
                && candidate.endUT > candidate.startUT
                && Math.Abs(candidate.startUT - zeroDuration.startUT) <= BoundaryPointUtTolerance;
        }

        private static List<TrajectoryPoint> CollectContinuingFrames(
            List<TrajectoryPoint> frames, double afterUT, double throughUT, string bodyName)
        {
            var result = new List<TrajectoryPoint>();
            double lastUT = afterUT;
            for (int i = 0; i < frames.Count; i++)
            {
                TrajectoryPoint frame = frames[i];
                if (frame.ut <= lastUT
                    || frame.ut > throughUT + BoundaryPointUtTolerance
                    || !string.Equals(frame.bodyName, bodyName, StringComparison.Ordinal))
                {
                    continue;
                }

                result.Add(frame);
                lastUT = frame.ut;
            }

            return result;
        }

        private static float MinIgnoringNaN(float a, float b)
        {
            if (float.IsNaN(a)) return b;
            if (float.IsNaN(b)) return a;
            return Math.Min(a, b);
        }

        private static float MaxIgnoringNaN(float a, float b)
        {
            if (float.IsNaN(a)) return b;
            if (float.IsNaN(b)) return a;
            return Math.Max(a, b);
        }

        internal static float ComputeBoundaryDiscontinuity(TrackSection prev, TrackSection next)
        {
            ParsekLog.Verbose(Tag, "ComputeBoundaryDiscontinuity: current-format wrapper used");
            return ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);
        }

        internal static float ComputeBoundaryDiscontinuity(
            TrackSection prev, TrackSection next, int recordingFormatVersion)
        {
            return MeasureBoundaryDiscontinuity(
                prev, next, recordingFormatVersion).Meters;
        }

        private static BoundaryDiscontinuityMeasurement GetBoundaryMeasurement(
            List<TrackSection> sections,
            List<BoundaryDiscontinuityMeasurement> measurements,
            int index,
            int recordingFormatVersion)
        {
            if (measurements != null
                && index >= 0
                && index < measurements.Count
                && measurements.Count == (sections?.Count ?? 0))
            {
                return measurements[index];
            }

            if (index <= 0)
                return BoundaryDiscontinuityMeasurement.Zero("first-section", "no-prev");

            return MeasureBoundaryDiscontinuity(
                sections[index - 1], sections[index], recordingFormatVersion);
        }

        private struct BoundaryDiscontinuityMeasurement
        {
            public float Meters;
            public string Branch;
            public string SkipReason;
            public double DtSeconds;
            public string AnchorKey;
            public string PrevPointSource;
            public string NextPointSource;

            public static BoundaryDiscontinuityMeasurement Zero(string branch, string reason)
            {
                return new BoundaryDiscontinuityMeasurement
                {
                    Meters = 0f,
                    Branch = branch ?? "not-measurable",
                    SkipReason = reason,
                    DtSeconds = 0.0,
                    AnchorKey = string.Empty,
                    PrevPointSource = string.Empty,
                    NextPointSource = string.Empty
                };
            }
        }

        private static BoundaryDiscontinuityMeasurement MeasureBoundaryDiscontinuity(
            TrackSection prev, TrackSection next, int recordingFormatVersion)
        {
            if (prev.frames == null || prev.frames.Count == 0)
                return BoundaryDiscontinuityMeasurement.Zero("not-measurable", "prev-no-frames");
            if (next.frames == null || next.frames.Count == 0)
                return BoundaryDiscontinuityMeasurement.Zero("not-measurable", "next-no-frames");

            TrajectoryPoint lastPrev = prev.frames[prev.frames.Count - 1];
            TrajectoryPoint firstNext = next.frames[0];
            double dtSeconds = firstNext.ut - lastPrev.ut;

            if (prev.referenceFrame == ReferenceFrame.Relative
                || next.referenceFrame == ReferenceFrame.Relative)
            {
                return MeasureRelativeAwareBoundary(
                    prev, next, recordingFormatVersion, lastPrev, firstNext, dtSeconds);
            }

            if (prev.referenceFrame != ReferenceFrame.Absolute
                || next.referenceFrame != ReferenceFrame.Absolute)
            {
                BoundaryDiscontinuityMeasurement skipped =
                    BoundaryDiscontinuityMeasurement.Zero(
                        "not-measurable", "orbital-checkpoint-boundary");
                skipped.DtSeconds = SanitizeMeasurementDt(dtSeconds);
                return skipped;
            }

            return MeasureBodyFixedBoundary(
                lastPrev, firstNext, dtSeconds, "absolute", string.Empty,
                "prev.frames.last", "next.frames.first");
        }

        private static BoundaryDiscontinuityMeasurement MeasureRelativeAwareBoundary(
            TrackSection prev, TrackSection next, int recordingFormatVersion,
            TrajectoryPoint lastPrev, TrajectoryPoint firstNext, double dtSeconds)
        {
            bool sameAnchorLargeDtRequiresShadow = false;
            if (prev.referenceFrame == ReferenceFrame.Relative
                && next.referenceFrame == ReferenceFrame.Relative)
            {
                string anchorKey;
                bool sameAnchor = HasSameRelativeAnchorIdentity(prev, next, out anchorKey);
                if (sameAnchor
                    && IsFinite(dtSeconds)
                    && Math.Abs(dtSeconds) <= RelativeAnchorLocalDeltaMaxDtSeconds)
                {
                    double dx = firstNext.latitude - lastPrev.latitude;
                    double dy = firstNext.longitude - lastPrev.longitude;
                    double dz = firstNext.altitude - lastPrev.altitude;
                    double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (!IsFinite(dist))
                        return BoundaryDiscontinuityMeasurement.Zero(
                            "not-measurable", "relative-anchor-local-nonfinite");

                    return new BoundaryDiscontinuityMeasurement
                    {
                        Meters = (float)dist,
                        Branch = "anchor-local",
                        SkipReason = null,
                        DtSeconds = SanitizeMeasurementDt(dtSeconds),
                        AnchorKey = anchorKey,
                        PrevPointSource = "prev.frames.last",
                        NextPointSource = "next.frames.first"
                    };
                }

                sameAnchorLargeDtRequiresShadow = sameAnchor;
            }

            string prevSource;
            string nextSource;
            string skipReason;
            TrajectoryPoint prevBodyFixed;
            TrajectoryPoint nextBodyFixed;
            if (!TryGetBodyFixedBoundaryPoint(
                    prev, useLast: true, recordingFormatVersion: recordingFormatVersion,
                    out prevBodyFixed, out prevSource, out skipReason))
            {
                return SkippedRelativeAwareMeasurement(
                    prev, next, dtSeconds,
                    sameAnchorLargeDtRequiresShadow
                        ? "same-anchor-shadow-required"
                        : "prev-" + skipReason);
            }
            if (!TryGetBodyFixedBoundaryPoint(
                    next, useLast: false, recordingFormatVersion: recordingFormatVersion,
                    out nextBodyFixed, out nextSource, out skipReason))
            {
                return SkippedRelativeAwareMeasurement(
                    prev, next, dtSeconds,
                    sameAnchorLargeDtRequiresShadow
                        ? "same-anchor-shadow-required"
                        : "next-" + skipReason);
            }

            string branch = prev.referenceFrame == ReferenceFrame.Relative
                || next.referenceFrame == ReferenceFrame.Relative
                    ? "body-fixed-primary"
                    : "absolute";
            return MeasureBodyFixedBoundary(
                prevBodyFixed, nextBodyFixed, dtSeconds, branch, string.Empty,
                prevSource, nextSource);
        }

        private static BoundaryDiscontinuityMeasurement SkippedRelativeAwareMeasurement(
            TrackSection prev, TrackSection next, double dtSeconds, string reason)
        {
            string branch = prev.referenceFrame == ReferenceFrame.Relative
                || next.referenceFrame == ReferenceFrame.Relative
                    ? "not-measurable"
                    : "absolute";
            return new BoundaryDiscontinuityMeasurement
            {
                Meters = 0f,
                Branch = branch,
                SkipReason = reason,
                DtSeconds = SanitizeMeasurementDt(dtSeconds),
                AnchorKey = string.Empty,
                PrevPointSource = string.Empty,
                NextPointSource = string.Empty
            };
        }

        private static BoundaryDiscontinuityMeasurement MeasureBodyFixedBoundary(
            TrajectoryPoint lastPrev, TrajectoryPoint firstNext, double dtSeconds,
            string branch, string anchorKey, string prevSource, string nextSource)
        {
            string prevBody = lastPrev.bodyName;
            string nextBody = firstNext.bodyName;
            if (!string.IsNullOrEmpty(prevBody)
                && !string.IsNullOrEmpty(nextBody)
                && !string.Equals(prevBody, nextBody, StringComparison.Ordinal))
            {
                return new BoundaryDiscontinuityMeasurement
                {
                    Meters = 0f,
                    Branch = branch,
                    SkipReason = "body-mismatch",
                    DtSeconds = SanitizeMeasurementDt(dtSeconds),
                    AnchorKey = anchorKey ?? string.Empty,
                    PrevPointSource = prevSource ?? string.Empty,
                    NextPointSource = nextSource ?? string.Empty
                };
            }

            if (!IsFinite(lastPrev.latitude) || !IsFinite(lastPrev.longitude)
                || !IsFinite(lastPrev.altitude) || !IsFinite(firstNext.latitude)
                || !IsFinite(firstNext.longitude) || !IsFinite(firstNext.altitude))
            {
                return new BoundaryDiscontinuityMeasurement
                {
                    Meters = 0f,
                    Branch = branch,
                    SkipReason = "point-data-nonfinite",
                    DtSeconds = SanitizeMeasurementDt(dtSeconds),
                    AnchorKey = anchorKey ?? string.Empty,
                    PrevPointSource = prevSource ?? string.Empty,
                    NextPointSource = nextSource ?? string.Empty
                };
            }

            double dAlt = firstNext.altitude - lastPrev.altitude;
            double bodyRadius = GetBodyRadius(lastPrev.bodyName);
            double dLat = (firstNext.latitude - lastPrev.latitude) * Math.PI / 180.0;
            double dLonDeg = firstNext.longitude - lastPrev.longitude;
            dLonDeg -= 360.0 * Math.Round(dLonDeg / 360.0);
            double dLon = dLonDeg * Math.PI / 180.0;
            double avgLat = (firstNext.latitude + lastPrev.latitude) * 0.5 * Math.PI / 180.0;
            double r = bodyRadius + (firstNext.altitude + lastPrev.altitude) * 0.5;
            double dNorth = dLat * r;
            double dEast = dLon * r * Math.Cos(avgLat);
            double dist = Math.Sqrt(dNorth * dNorth + dEast * dEast + dAlt * dAlt);

            if (!IsFinite(dist))
            {
                return new BoundaryDiscontinuityMeasurement
                {
                    Meters = 0f,
                    Branch = branch,
                    SkipReason = "distance-nonfinite",
                    DtSeconds = SanitizeMeasurementDt(dtSeconds),
                    AnchorKey = anchorKey ?? string.Empty,
                    PrevPointSource = prevSource ?? string.Empty,
                    NextPointSource = nextSource ?? string.Empty
                };
            }

            return new BoundaryDiscontinuityMeasurement
            {
                Meters = (float)dist,
                Branch = branch,
                SkipReason = null,
                DtSeconds = SanitizeMeasurementDt(dtSeconds),
                AnchorKey = anchorKey ?? string.Empty,
                PrevPointSource = prevSource ?? string.Empty,
                NextPointSource = nextSource ?? string.Empty
            };
        }

        private static bool TryGetBodyFixedBoundaryPoint(
            TrackSection section, bool useLast, int recordingFormatVersion,
            out TrajectoryPoint point, out string source, out string reason)
        {
            point = default(TrajectoryPoint);
            source = string.Empty;
            reason = null;

            if (section.referenceFrame == ReferenceFrame.Absolute)
            {
                if (section.frames == null || section.frames.Count == 0)
                {
                    reason = "absolute-no-frames";
                    return false;
                }

                int index = useLast ? section.frames.Count - 1 : 0;
                point = section.frames[index];
                source = useLast ? "frames.last" : "frames.first";
                return true;
            }

            if (section.referenceFrame != ReferenceFrame.Relative)
            {
                reason = "orbital-checkpoint-no-body-fixed-frame";
                return false;
            }

            if (section.frames == null || section.frames.Count == 0)
            {
                reason = "relative-no-frames";
                return false;
            }
            if (section.bodyFixedFrames == null || section.bodyFixedFrames.Count == 0)
            {
                reason = "relative-shadow-missing";
                return false;
            }

            TrajectoryPoint ordinary = useLast
                ? section.frames[section.frames.Count - 1]
                : section.frames[0];
            if (!IsFinite(ordinary.ut))
            {
                reason = "relative-frame-ut-nonfinite";
                return false;
            }

            int start = useLast ? section.bodyFixedFrames.Count - 1 : 0;
            int step = useLast ? -1 : 1;
            for (int i = start; i >= 0 && i < section.bodyFixedFrames.Count; i += step)
            {
                TrajectoryPoint candidate = section.bodyFixedFrames[i];
                if (IsFinite(candidate.ut)
                    && Math.Abs(candidate.ut - ordinary.ut) <= BoundaryPointUtTolerance)
                {
                    point = candidate;
                    source = useLast ? "bodyFixedFrames.match-last" : "bodyFixedFrames.match-first";
                    return true;
                }
            }

            reason = "relative-shadow-ut-mismatch";
            return false;
        }

        private static bool HasSameRelativeAnchorIdentity(
            TrackSection prev, TrackSection next, out string anchorKey)
        {
            anchorKey = string.Empty;
            if (prev.referenceFrame != ReferenceFrame.Relative
                || next.referenceFrame != ReferenceFrame.Relative)
                return false;

            if (!string.IsNullOrWhiteSpace(prev.anchorRecordingId)
                || !string.IsNullOrWhiteSpace(next.anchorRecordingId))
            {
                if (string.IsNullOrWhiteSpace(prev.anchorRecordingId)
                    || string.IsNullOrWhiteSpace(next.anchorRecordingId)
                    || !StringComparer.Ordinal.Equals(
                        prev.anchorRecordingId, next.anchorRecordingId))
                    return false;

                anchorKey = "recording:" + prev.anchorRecordingId;
                return true;
            }

            if (prev.anchorVesselId == 0u || next.anchorVesselId == 0u)
                return false;

            if (prev.anchorVesselId != next.anchorVesselId)
                return false;

            anchorKey = "pid:" + prev.anchorVesselId.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        private static double SanitizeMeasurementDt(double dtSeconds)
        {
            return IsFinite(dtSeconds) ? dtSeconds : 0.0;
        }

        private static string FormatBoundaryDiscontinuityRatio(
            float discMeters, double expectedMeters)
        {
            if (!IsFinite(discMeters) || !IsFinite(expectedMeters))
                return "NaN";

            if (expectedMeters == 0.0)
                return "inf";

            double ratio = (double)discMeters / expectedMeters;
            if (!IsFinite(ratio))
                return ratio > 0.0 ? "inf" : "NaN";

            return ratio.ToString("F2", CultureInfo.InvariantCulture);
        }

        private static int HealBackgroundActiveUnrecordedGapBoundaries(
            string recId, string vesselName, List<TrackSection> sections,
            int recordingFormatVersion, out List<TrackSection> preHealSections)
        {
            preHealSections = null;
            if (sections == null || sections.Count < 2)
                return 0;

            var ic = CultureInfo.InvariantCulture;
            int healed = 0;

            for (int i = 1; i < sections.Count; i++)
            {
                TrackSection prev = sections[i - 1];
                TrackSection next = sections[i];
                // #580 is specifically a resume-into-active seam: Background holds
                // the tail and Active owns the next authoritative head. Leave the
                // reverse direction diagnostic-only until its sampling semantics are
                // proven equivalent.
                if (prev.source != TrackSectionSource.Background
                    || next.source != TrackSectionSource.Active
                    || prev.referenceFrame != next.referenceFrame
                    || prev.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    continue;
                }

                BoundaryDiscontinuityMeasurement measurement =
                    MeasureBoundaryDiscontinuity(prev, next, recordingFormatVersion);
                float disc = measurement.Meters;
                if (disc <= 1.0f)
                    continue;

                ClassifyBoundaryDiscontinuity(
                    prev,
                    next,
                    hasPrev: true,
                    discMeters: disc,
                    out double dt,
                    out double expectedM,
                    out string cause);
                if (cause != "unrecorded-gap")
                    continue;

                if (prev.referenceFrame == ReferenceFrame.Relative)
                {
                    ParsekLog.Verbose(Tag,
                        $"MergeTree: skipped unrecorded-gap heal at section[{i}] " +
                        $"ut={next.startUT.ToString("F2", ic)} vessel='{vesselName}' " +
                        $"recId={recId} prevSrc={prev.source} nextSrc={next.source} " +
                        $"dt={dt.ToString("F2", ic)}s expectedFromVel={expectedM.ToString("F2", ic)}m " +
                        $"reason=relative-healer-deferred branch={measurement.Branch}");
                    continue;
                }

                if (!TryBuildBoundarySeamPoint(
                        prev, next, next.startUT, out TrajectoryPoint seamPoint, out string reason))
                {
                    ParsekLog.Warn(Tag,
                        $"MergeTree: unable to heal unrecorded-gap at section[{i}] " +
                        $"ut={next.startUT.ToString("F2", ic)} vessel='{vesselName}' " +
                        $"recId={recId} prevSrc={prev.source} nextSrc={next.source} " +
                        $"dt={dt.ToString("F2", ic)}s expectedFromVel={expectedM.ToString("F2", ic)}m " +
                        $"reason={reason}");
                    continue;
                }

                bool appended = TryAppendSeamPoint(ref prev, seamPoint);
                bool prepended = TryPrependSeamPoint(ref next, seamPoint);
                if (!appended || !prepended)
                {
                    ParsekLog.Warn(Tag,
                        $"MergeTree: unable to heal unrecorded-gap at section[{i}] " +
                        $"ut={next.startUT.ToString("F2", ic)} vessel='{vesselName}' " +
                        $"recId={recId} prevSrc={prev.source} nextSrc={next.source} " +
                        $"dt={dt.ToString("F2", ic)}s expectedFromVel={expectedM.ToString("F2", ic)}m " +
                        $"reason=seam-insert-failed");
                    continue;
                }

                if (preHealSections == null)
                    preHealSections = CloneTrackSections(sections);
                sections[i - 1] = prev;
                sections[i] = next;
                healed++;

                float residual = ComputeBoundaryDiscontinuity(
                    prev, next, recordingFormatVersion);
                ParsekLog.Info(Tag,
                    $"MergeTree: healed unrecorded-gap at section[{i}] " +
                    $"ut={next.startUT.ToString("F2", ic)} vessel='{vesselName}' " +
                    $"recId={recId} prevRef={prev.referenceFrame} nextRef={next.referenceFrame} " +
                    $"prevSrc={prev.source} nextSrc={next.source} " +
                    $"dt={dt.ToString("F2", ic)}s expectedFromVel={expectedM.ToString("F2", ic)}m " +
                    $"insertedBoundaryPointUT={seamPoint.ut.ToString("F2", ic)} " +
                    $"residual={residual.ToString("F2", ic)}m cause=unrecorded-gap #580");
            }

            return healed;
        }

        private static List<BoundaryDiscontinuityMeasurement> RecomputeBoundaryDiscontinuities(
            List<TrackSection> sections, int recordingFormatVersion)
        {
            var measurements = new List<BoundaryDiscontinuityMeasurement>();
            if (sections == null || sections.Count == 0)
                return measurements;

            TrackSection first = sections[0];
            first.boundaryDiscontinuityMeters = 0f;
            sections[0] = first;
            measurements.Add(BoundaryDiscontinuityMeasurement.Zero("first-section", "no-prev"));

            for (int i = 1; i < sections.Count; i++)
            {
                TrackSection section = sections[i];
                BoundaryDiscontinuityMeasurement measurement =
                    MeasureBoundaryDiscontinuity(
                        sections[i - 1], section, recordingFormatVersion);
                section.boundaryDiscontinuityMeters = measurement.Meters;
                sections[i] = section;
                measurements.Add(measurement);
            }

            return measurements;
        }

        private static List<TrackSection> CloneTrackSections(List<TrackSection> sections)
        {
            var clones = new List<TrackSection>();
            if (sections == null)
                return clones;

            for (int i = 0; i < sections.Count; i++)
            {
                TrackSection clone = sections[i];
                if (clone.frames != null)
                    clone.frames = new List<TrajectoryPoint>(clone.frames);
                if (clone.bodyFixedFrames != null)
                    clone.bodyFixedFrames = new List<TrajectoryPoint>(clone.bodyFixedFrames);
                if (clone.checkpoints != null)
                    clone.checkpoints = new List<OrbitSegment>(clone.checkpoints);
                clones.Add(clone);
            }

            return clones;
        }

        private static bool TryBuildBoundarySeamPoint(
            TrackSection prev, TrackSection next, double boundaryUT,
            out TrajectoryPoint seamPoint, out string reason)
        {
            seamPoint = default(TrajectoryPoint);
            reason = null;

            if (prev.frames == null || prev.frames.Count == 0)
            {
                reason = "prev-no-frames";
                return false;
            }
            if (next.frames == null || next.frames.Count == 0)
            {
                reason = "next-no-frames";
                return false;
            }
            if (!IsFinite(boundaryUT))
            {
                reason = "boundary-ut-nonfinite";
                return false;
            }

            TrajectoryPoint prevPoint = prev.frames[prev.frames.Count - 1];
            TrajectoryPoint nextPoint = next.frames[0];
            if (!IsFinite(prevPoint.ut) || !IsFinite(nextPoint.ut))
            {
                reason = "point-ut-nonfinite";
                return false;
            }
            if (!string.Equals(prevPoint.bodyName, nextPoint.bodyName, StringComparison.Ordinal))
            {
                reason = "body-mismatch";
                return false;
            }
            if (!IsFinite(prevPoint.latitude) || !IsFinite(prevPoint.longitude)
                || !IsFinite(prevPoint.altitude) || !IsFinite(nextPoint.latitude)
                || !IsFinite(nextPoint.longitude) || !IsFinite(nextPoint.altitude)
                || !IsFiniteVector3(prevPoint.velocity) || !IsFiniteVector3(nextPoint.velocity)
                || !IsFiniteQuaternion(prevPoint.rotation) || !IsFiniteQuaternion(nextPoint.rotation))
            {
                reason = "point-data-nonfinite";
                return false;
            }

            const double epsilon = 1e-6;
            double span = nextPoint.ut - prevPoint.ut;
            if (Math.Abs(boundaryUT - prevPoint.ut) <= epsilon)
            {
                seamPoint = prevPoint;
                seamPoint.ut = boundaryUT;
                return true;
            }
            if (Math.Abs(boundaryUT - nextPoint.ut) <= epsilon)
            {
                seamPoint = nextPoint;
                seamPoint.ut = boundaryUT;
                return true;
            }
            if (span <= epsilon)
            {
                reason = "non-positive-span";
                return false;
            }

            double t = (boundaryUT - prevPoint.ut) / span;
            if (t < -epsilon || t > 1.0 + epsilon)
            {
                reason = "boundary-outside-point-span";
                return false;
            }

            float tf = Mathf.Clamp01((float)t);
            seamPoint = new TrajectoryPoint
            {
                ut = boundaryUT,
                latitude = Lerp(prevPoint.latitude, nextPoint.latitude, t),
                longitude = TrajectoryMath.LerpLongitudeDegrees(prevPoint.longitude, nextPoint.longitude, t),
                altitude = Lerp(prevPoint.altitude, nextPoint.altitude, t),
                rotation = LerpRotation(prevPoint.rotation, nextPoint.rotation, tf),
                velocity = Vector3.Lerp(prevPoint.velocity, nextPoint.velocity, tf),
                bodyName = prevPoint.bodyName,
                funds = prevPoint.funds,
                science = prevPoint.science,
                reputation = prevPoint.reputation,
                // Phase 7: lerp clearance across the seam (NaN propagates).
                recordedGroundClearance = Lerp(
                    prevPoint.recordedGroundClearance, nextPoint.recordedGroundClearance, t)
            };
            return true;
        }

        private static bool TryAppendSeamPoint(ref TrackSection section, TrajectoryPoint seamPoint)
        {
            if (section.frames == null)
            {
                section.frames = new List<TrajectoryPoint>();
            }
            else
            {
                if (section.frames.Count > 0)
                {
                    TrajectoryPoint last = section.frames[section.frames.Count - 1];
                    if (SameBoundaryPoint(last, seamPoint))
                        return true;
                    if (last.ut > seamPoint.ut)
                        return false;
                }

                section.frames = new List<TrajectoryPoint>(section.frames);
            }

            section.frames.Add(seamPoint);
            ExpandAltitudeRange(ref section, seamPoint.altitude);
            return true;
        }

        private static bool TryPrependSeamPoint(ref TrackSection section, TrajectoryPoint seamPoint)
        {
            if (section.frames == null)
            {
                section.frames = new List<TrajectoryPoint>();
            }
            else
            {
                if (section.frames.Count > 0)
                {
                    TrajectoryPoint first = section.frames[0];
                    if (SameBoundaryPoint(first, seamPoint))
                        return true;
                    if (first.ut < seamPoint.ut)
                        return false;
                }

                section.frames = new List<TrajectoryPoint>(section.frames);
            }

            section.frames.Insert(0, seamPoint);
            ExpandAltitudeRange(ref section, seamPoint.altitude);
            return true;
        }

        private static void ExpandAltitudeRange(ref TrackSection section, double altitude)
        {
            // The healer only inserts after TryBuildBoundarySeamPoint has verified
            // non-empty frame lists; NaN guards keep synthetic tests and legacy
            // sections from narrowing an uninitialized range.
            float value = (float)altitude;
            if (float.IsNaN(section.minAltitude) || value < section.minAltitude)
                section.minAltitude = value;
            if (float.IsNaN(section.maxAltitude) || value > section.maxAltitude)
                section.maxAltitude = value;
        }

        private static bool SameBoundaryPoint(TrajectoryPoint a, TrajectoryPoint b)
        {
            const double epsilon = 1e-6;
            return Math.Abs(a.ut - b.ut) <= epsilon
                && Math.Abs(a.latitude - b.latitude) <= epsilon
                && Math.Abs(a.longitude - b.longitude) <= epsilon
                && Math.Abs(a.altitude - b.altitude) <= epsilon
                && string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal);
        }

        private static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * t;
        }

        private static Quaternion LerpRotation(Quaternion a, Quaternion b, float t)
        {
            // UnityEngine.Quaternion.Slerp is an engine internal call and throws under
            // the net472 headless test runner, so use hemisphere-corrected NLERP for
            // this visual seam glue instead.
            float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
            if (dot < 0f)
                b = new Quaternion(-b.x, -b.y, -b.z, -b.w);

            return NormalizeQuaternion(new Quaternion(
                a.x + (b.x - a.x) * t,
                a.y + (b.y - a.y) * t,
                a.z + (b.z - a.z) * t,
                a.w + (b.w - a.w) * t));
        }

        private static Quaternion NormalizeQuaternion(Quaternion q)
        {
            double magnitude = Math.Sqrt(
                (double)q.x * q.x
                + (double)q.y * q.y
                + (double)q.z * q.z
                + (double)q.w * q.w);
            if (!IsFinite(magnitude) || magnitude < 0.001)
                return new Quaternion(0f, 0f, 0f, 1f);

            float inv = (float)(1.0 / magnitude);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        /// <summary>
        /// Merges two PartEvent lists, deduplicating by (ut, partPersistentId, eventType)
        /// and sorting by UT with stable semantics so same-UT events keep their insertion
        /// order — critical for terminal Shutdowns at chain boundaries to stay before
        /// continuation seed EngineIgnited events (#287).
        /// </summary>
        internal static List<PartEvent> MergePartEvents(List<PartEvent> eventsA, List<PartEvent> eventsB)
        {
            var merged = new List<PartEvent>();
            var seen = new HashSet<string>();

            AddEventsWithDedup(merged, seen, eventsA);
            AddEventsWithDedup(merged, seen, eventsB);

            merged = FlightRecorder.StableSortPartEventsByUT(merged);

            ParsekLog.Verbose(Tag,
                $"MergePartEvents: inputA={eventsA?.Count ?? 0} inputB={eventsB?.Count ?? 0} " +
                $"output={merged.Count} deduped={((eventsA?.Count ?? 0) + (eventsB?.Count ?? 0)) - merged.Count}");

            return merged;
        }

        // --- Private helpers ---

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFiniteVector3(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private static bool IsFiniteQuaternion(Quaternion value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z)
                && !float.IsNaN(value.w) && !float.IsInfinity(value.w);
        }

        private static void AddEventsWithDedup(
            List<PartEvent> merged, HashSet<string> seen, List<PartEvent> events)
        {
            if (events == null) return;

            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < events.Count; i++)
            {
                PartEvent e = events[i];
                string key = string.Concat(
                    e.ut.ToString("R", ic), "|",
                    e.partPersistentId.ToString(ic), "|",
                    ((int)e.eventType).ToString(ic), "|",
                    e.moduleIndex.ToString(ic), "|",
                    e.value.ToString("R", ic));

                if (seen.Add(key))
                    merged.Add(e);
            }
        }

        /// <summary>
        /// Trims a trajectory frame list to only include frames within [startUT, endUT].
        /// Returns null if input is null or result is empty.
        /// </summary>
        private static List<TrajectoryPoint> TrimFrames(
            List<TrajectoryPoint> frames, double startUT, double endUT)
        {
            if (frames == null || frames.Count == 0)
                return null;

            var trimmed = new List<TrajectoryPoint>();
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames[i].ut >= startUT && frames[i].ut <= endUT)
                    trimmed.Add(frames[i]);
            }

            return trimmed.Count > 0 ? trimmed : null;
        }

        /// <summary>
        /// Trims a checkpoint list to only include checkpoints within [startUT, endUT].
        /// Returns null if input is null or result is empty.
        /// </summary>
        private static List<OrbitSegment> TrimCheckpoints(
            List<OrbitSegment> checkpoints, double startUT, double endUT)
        {
            if (checkpoints == null || checkpoints.Count == 0)
                return null;

            var trimmed = new List<OrbitSegment>();
            for (int i = 0; i < checkpoints.Count; i++)
            {
                OrbitSegment clipped;
                if (OrbitSegmentCheckpointBridge.TryTrimOrbitSegmentToRange(
                        checkpoints[i], startUT, endUT, out clipped))
                {
                    trimmed.Add(clipped);
                }
            }

            return trimmed.Count > 0 ? trimmed : null;
        }

        /// <summary>
        /// Counts how many overlaps were resolved by comparing input and output sections.
        /// An overlap is resolved when an output section has different UT bounds than
        /// any corresponding input section, or when input sections were dropped entirely.
        /// </summary>
        private static int CountOverlapsResolved(
            List<TrackSection> input, List<TrackSection> output)
        {
            if (input == null || input.Count <= 1)
                return 0;

            // Simple heuristic: count input sections that were trimmed or split
            int count = 0;
            var outputBounds = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;

            for (int i = 0; i < output.Count; i++)
            {
                outputBounds.Add(string.Concat(
                    output[i].startUT.ToString("R", ic), "|",
                    output[i].endUT.ToString("R", ic), "|",
                    ((int)output[i].source).ToString(ic)));
            }

            for (int i = 0; i < input.Count; i++)
            {
                string key = string.Concat(
                    input[i].startUT.ToString("R", ic), "|",
                    input[i].endUT.ToString("R", ic), "|",
                    ((int)input[i].source).ToString(ic));

                if (!outputBounds.Contains(key))
                    count++;
            }

            return count;
        }
    }
}
