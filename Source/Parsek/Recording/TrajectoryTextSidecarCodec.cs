using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal static class TrajectoryTextSidecarCodec
    {
        #region Trajectory Serialization

        private static void SerializePoint(ConfigNode parent, TrajectoryPoint pt, CultureInfo ic)
        {
            ConfigNode ptNode = parent.AddNode("POINT");
            SerializePointValues(ptNode, pt, ic);
        }

        private static void SerializePointValues(ConfigNode ptNode, TrajectoryPoint pt, CultureInfo ic)
        {
            ptNode.AddValue("ut", pt.ut.ToString("R", ic));
            ptNode.AddValue("lat", pt.latitude.ToString("R", ic));
            ptNode.AddValue("lon", pt.longitude.ToString("R", ic));
            ptNode.AddValue("alt", pt.altitude.ToString("R", ic));
            ptNode.AddValue("rotX", pt.rotation.x.ToString("R", ic));
            ptNode.AddValue("rotY", pt.rotation.y.ToString("R", ic));
            ptNode.AddValue("rotZ", pt.rotation.z.ToString("R", ic));
            ptNode.AddValue("rotW", pt.rotation.w.ToString("R", ic));
            ptNode.AddValue("body", pt.bodyName);
            ptNode.AddValue("velX", pt.velocity.x.ToString("R", ic));
            ptNode.AddValue("velY", pt.velocity.y.ToString("R", ic));
            ptNode.AddValue("velZ", pt.velocity.z.ToString("R", ic));
            ptNode.AddValue("funds", pt.funds.ToString("R", ic));
            ptNode.AddValue("science", pt.science.ToString("R", ic));
            ptNode.AddValue("rep", pt.reputation.ToString("R", ic));
            // Phase 7: emit recordedGroundClearance only when finite. Non-
            // SurfaceMobile points carry NaN and the text mirror stays terse;
            // SurfaceMobile points emit a real clearance value so a debug-time
            // `.prec.txt` mirror is sufficient to reason about Phase 7 terrain
            // correction without dropping into the binary codec.
            if (!double.IsNaN(pt.recordedGroundClearance))
            {
                ptNode.AddValue("clearance", pt.recordedGroundClearance.ToString("R", ic));
            }
            // Phase 9: emit `flags` only when non-zero. The vast majority of
            // points carry flags=0 (regular tick samples); only structural-
            // event-aligned snapshots have a populated flag byte. Skipping
            // zero values keeps debug mirrors terse and makes flagged points
            // visible at a glance when scanning a `.prec.txt`.
            if (pt.flags != 0)
            {
                ptNode.AddValue("flags", pt.flags.ToString(ic));
            }
        }

        private static TrajectoryPoint DeserializePoint(ConfigNode ptNode, NumberStyles ns, CultureInfo ic)
        {
            // Phase 7: text codec is the debug mirror only (post-refactor-4 the
            // canonical sidecar is binary). Default clearance to NaN sentinel —
            // legacy text mirrors lack the `clearance` value entirely and must
            // play back via the legacy altitude path.
            var pt = new TrajectoryPoint
            {
                recordedGroundClearance = double.NaN
            };

            double.TryParse(ptNode.GetValue("ut"), ns, ic, out pt.ut);
            double.TryParse(ptNode.GetValue("lat"), ns, ic, out pt.latitude);
            double.TryParse(ptNode.GetValue("lon"), ns, ic, out pt.longitude);
            double.TryParse(ptNode.GetValue("alt"), ns, ic, out pt.altitude);

            float rx, ry, rz, rw;
            float.TryParse(ptNode.GetValue("rotX"), ns, ic, out rx);
            float.TryParse(ptNode.GetValue("rotY"), ns, ic, out ry);
            float.TryParse(ptNode.GetValue("rotZ"), ns, ic, out rz);
            float.TryParse(ptNode.GetValue("rotW"), ns, ic, out rw);
            pt.rotation = new Quaternion(rx, ry, rz, rw);

            pt.bodyName = ptNode.GetValue("body") ?? "Kerbin";

            float velX, velY, velZ;
            float.TryParse(ptNode.GetValue("velX"), ns, ic, out velX);
            float.TryParse(ptNode.GetValue("velY"), ns, ic, out velY);
            float.TryParse(ptNode.GetValue("velZ"), ns, ic, out velZ);
            pt.velocity = new Vector3(velX, velY, velZ);

            double funds;
            double.TryParse(ptNode.GetValue("funds"), ns, ic, out funds);
            pt.funds = funds;

            float science, rep;
            float.TryParse(ptNode.GetValue("science"), ns, ic, out science);
            float.TryParse(ptNode.GetValue("rep"), ns, ic, out rep);
            pt.science = science;
            pt.reputation = rep;

            // Phase 7: parse `clearance` if present. Absent ⇒ NaN sentinel
            // (already set by the field initializer above) ⇒ legacy fallback
            // to stored altitude at render time.
            string clearanceRaw = ptNode.GetValue("clearance");
            if (!string.IsNullOrEmpty(clearanceRaw))
            {
                double clearance;
                if (double.TryParse(clearanceRaw, ns, ic, out clearance))
                {
                    pt.recordedGroundClearance = clearance;
                }
            }

            // Phase 9: parse `flags` if present. Absent ⇒ flags = 0 (legacy
            // mirror or non-structural-event point) ⇒ AnchorCandidateBuilder
            // falls through to interpolated event ε per design doc §15.17.
            string flagsRaw = ptNode.GetValue("flags");
            if (!string.IsNullOrEmpty(flagsRaw))
            {
                byte flags;
                if (byte.TryParse(flagsRaw, ns, ic, out flags))
                {
                    pt.flags = flags;
                }
            }

            return pt;
        }

        internal static void SerializeOrbitSegment(
            ConfigNode parent,
            OrbitSegment seg,
            CultureInfo ic)
        {
            ConfigNode segNode = parent.AddNode("ORBIT_SEGMENT");
            segNode.AddValue("startUT", seg.startUT.ToString("R", ic));
            segNode.AddValue("endUT", seg.endUT.ToString("R", ic));
            segNode.AddValue("inc", seg.inclination.ToString("R", ic));
            segNode.AddValue("ecc", seg.eccentricity.ToString("R", ic));
            segNode.AddValue("sma", seg.semiMajorAxis.ToString("R", ic));
            segNode.AddValue("lan", seg.longitudeOfAscendingNode.ToString("R", ic));
            segNode.AddValue("argPe", seg.argumentOfPeriapsis.ToString("R", ic));
            segNode.AddValue("mna", seg.meanAnomalyAtEpoch.ToString("R", ic));
            segNode.AddValue("epoch", seg.epoch.ToString("R", ic));
            segNode.AddValue("body", seg.bodyName);
            segNode.AddValue("isPredicted", seg.isPredicted ? "True" : "False");
            if (TrajectoryMath.HasOrbitalFrameRotation(seg))
            {
                segNode.AddValue("ofrX", seg.orbitalFrameRotation.x.ToString("R", ic));
                segNode.AddValue("ofrY", seg.orbitalFrameRotation.y.ToString("R", ic));
                segNode.AddValue("ofrZ", seg.orbitalFrameRotation.z.ToString("R", ic));
                segNode.AddValue("ofrW", seg.orbitalFrameRotation.w.ToString("R", ic));
            }
            if (TrajectoryMath.IsSpinning(seg))
            {
                segNode.AddValue("avX", seg.angularVelocity.x.ToString("R", ic));
                segNode.AddValue("avY", seg.angularVelocity.y.ToString("R", ic));
                segNode.AddValue("avZ", seg.angularVelocity.z.ToString("R", ic));
            }
        }

        internal static OrbitSegment DeserializeOrbitSegment(ConfigNode segNode, NumberStyles ns, CultureInfo ic)
        {
            var seg = new OrbitSegment();

            double.TryParse(segNode.GetValue("startUT"), ns, ic, out seg.startUT);
            double.TryParse(segNode.GetValue("endUT"), ns, ic, out seg.endUT);
            double.TryParse(segNode.GetValue("inc"), ns, ic, out seg.inclination);
            double.TryParse(segNode.GetValue("ecc"), ns, ic, out seg.eccentricity);
            double.TryParse(segNode.GetValue("sma"), ns, ic, out seg.semiMajorAxis);
            double.TryParse(segNode.GetValue("lan"), ns, ic, out seg.longitudeOfAscendingNode);
            double.TryParse(segNode.GetValue("argPe"), ns, ic, out seg.argumentOfPeriapsis);
            double.TryParse(segNode.GetValue("mna"), ns, ic, out seg.meanAnomalyAtEpoch);
            double.TryParse(segNode.GetValue("epoch"), ns, ic, out seg.epoch);
            seg.bodyName = segNode.GetValue("body") ?? "Kerbin";
            bool.TryParse(segNode.GetValue("isPredicted"), out seg.isPredicted);

            float ofrX, ofrY, ofrZ, ofrW;
            if (float.TryParse(segNode.GetValue("ofrX"), ns, ic, out ofrX) &&
                float.TryParse(segNode.GetValue("ofrY"), ns, ic, out ofrY) &&
                float.TryParse(segNode.GetValue("ofrZ"), ns, ic, out ofrZ) &&
                float.TryParse(segNode.GetValue("ofrW"), ns, ic, out ofrW))
            {
                seg.orbitalFrameRotation = new Quaternion(ofrX, ofrY, ofrZ, ofrW);
            }

            float avX, avY, avZ;
            if (float.TryParse(segNode.GetValue("avX"), ns, ic, out avX) &&
                float.TryParse(segNode.GetValue("avY"), ns, ic, out avY) &&
                float.TryParse(segNode.GetValue("avZ"), ns, ic, out avZ))
            {
                seg.angularVelocity = new Vector3(avX, avY, avZ);
            }

            return seg;
        }

        private const string SectionAuthoritativeHeaderKey = "sectionAuthoritative";

        private static void EnsureTrajectoryHeader(ConfigNode targetNode, Recording rec)
        {
            if (targetNode == null || rec == null)
                return;

            if (string.IsNullOrEmpty(targetNode.GetValue("version")))
            {
                targetNode.AddValue("version",
                    rec.RecordingFormatVersion.ToString(CultureInfo.InvariantCulture));
            }

            if (string.IsNullOrEmpty(targetNode.GetValue("recordingSchemaGeneration")))
            {
                targetNode.AddValue("recordingSchemaGeneration",
                    rec.RecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture));
            }

            if (string.IsNullOrEmpty(targetNode.GetValue("recordingId")) &&
                !string.IsNullOrEmpty(rec.RecordingId))
            {
                targetNode.AddValue("recordingId", rec.RecordingId);
            }
        }

        private static void SetSectionAuthoritativeHeader(ConfigNode targetNode, bool useSectionAuthoritative)
        {
            if (targetNode == null)
                return;

            string value = useSectionAuthoritative ? "True" : "False";
            if (targetNode.HasValue(SectionAuthoritativeHeaderKey))
                targetNode.SetValue(SectionAuthoritativeHeaderKey, value, true);
            else
                targetNode.AddValue(SectionAuthoritativeHeaderKey, value);
        }

        internal static bool HasTrackSectionPayloadMatchingFlatTrajectory(
            Recording rec,
            bool allowRelativeSections = false)
        {
            return rec != null
                && HasTrackSectionPayloadMatchingFlatTrajectory(
                    rec.TrackSections, rec.Points, rec.OrbitSegments, rec.RecordingId, allowRelativeSections);
        }

        /// <summary>
        /// List-level core of <see cref="HasTrackSectionPayloadMatchingFlatTrajectory(Recording, bool)"/>.
        /// <paramref name="recordingId"/> only keys and labels the slow-check Warn.
        /// </summary>
        internal static bool HasTrackSectionPayloadMatchingFlatTrajectory(
            List<TrackSection> tracks,
            List<TrajectoryPoint> points,
            List<OrbitSegment> orbitSegments,
            string recordingId,
            bool allowRelativeSections = false)
        {
            return tracks != null
                && tracks.Count > 0
                && HasCompleteTrackSectionPayloadForFlatSync(tracks, allowRelativeSections)
                && FlatTrajectoryExactlyMatchesTrackSectionPayload(tracks, points, orbitSegments, recordingId);
        }

        internal static bool FlatTrajectoryExtendsTrackSectionPayload(
            Recording rec,
            List<TrackSection> tracks,
            bool allowRelativeSections = false)
        {
            if (rec == null
                || tracks == null
                || tracks.Count == 0
                || !HasCompleteTrackSectionPayloadForFlatSync(tracks, allowRelativeSections))
            {
                return false;
            }

            var rebuiltPoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(tracks, rebuiltPoints);
            var flatPoints = rec.Points ?? new List<TrajectoryPoint>();
            if (flatPoints.Count < rebuiltPoints.Count)
                return false;
            for (int i = 0; i < rebuiltPoints.Count; i++)
            {
                if (!TrajectoryPointEquals(rebuiltPoints[i], flatPoints[i]))
                    return false;
            }

            var rebuiltOrbitSegments = new List<OrbitSegment>();
            RebuildOrbitSegmentsFromTrackSections(tracks, rebuiltOrbitSegments);
            var flatOrbitSegments = rec.OrbitSegments ?? new List<OrbitSegment>();
            if (flatOrbitSegments.Count < rebuiltOrbitSegments.Count)
                return false;
            for (int i = 0; i < rebuiltOrbitSegments.Count; i++)
            {
                if (!OrbitSegmentEquals(rebuiltOrbitSegments[i], flatOrbitSegments[i]))
                    return false;
            }

            bool pointsExtend = false;
            if (flatPoints.Count > rebuiltPoints.Count)
            {
                int suffixStart = FindSafeTrajectoryPointSuffixStart(flatPoints, rebuiltPoints);
                if (suffixStart < 0)
                    return false;

                var extendedPoints = new List<TrajectoryPoint>(rebuiltPoints);
                AppendTrajectoryPointSuffix(extendedPoints, flatPoints, suffixStart);
                if (!TrajectoryPointListIsMonotonicNonDecreasing(extendedPoints))
                    return false;

                pointsExtend = extendedPoints.Count > rebuiltPoints.Count;
                if (!pointsExtend)
                    return false;
            }

            bool orbitSegmentsExtend = false;
            if (flatOrbitSegments.Count > rebuiltOrbitSegments.Count)
            {
                int suffixStart = FindSafeOrbitSegmentSuffixStart(flatOrbitSegments, rebuiltOrbitSegments);
                if (suffixStart < 0)
                    return false;

                var extendedOrbitSegments = new List<OrbitSegment>(rebuiltOrbitSegments);
                AppendOrbitSegmentSuffix(extendedOrbitSegments, flatOrbitSegments, suffixStart);
                if (!OrbitSegmentListIsMonotonicNonDecreasing(extendedOrbitSegments))
                    return false;

                orbitSegmentsExtend = extendedOrbitSegments.Count > rebuiltOrbitSegments.Count;
                if (!orbitSegmentsExtend)
                    return false;
            }

            return pointsExtend || orbitSegmentsExtend;
        }

        internal static bool TrySyncFlatTrajectoryFromTrackSectionsPreservingFlatTail(
            Recording target,
            Recording source,
            List<TrackSection> tailReferenceTracks,
            bool allowRelativeSections = false)
        {
            if (target == null
                || source == null
                || tailReferenceTracks == null
                || !HasCompleteTrackSectionPayloadForFlatSync(target.TrackSections, allowRelativeSections)
                || !HasCompleteTrackSectionPayloadForFlatSync(tailReferenceTracks, allowRelativeSections))
            {
                return false;
            }

            var referencePoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(tailReferenceTracks, referencePoints);
            var sourcePoints = source.Points ?? new List<TrajectoryPoint>();
            if (sourcePoints.Count < referencePoints.Count)
                return false;
            for (int i = 0; i < referencePoints.Count; i++)
            {
                if (!TrajectoryPointEquals(referencePoints[i], sourcePoints[i]))
                    return false;
            }

            int pointSuffixStart = -1;
            if (sourcePoints.Count > referencePoints.Count)
            {
                pointSuffixStart = FindSafeTrajectoryPointSuffixStart(sourcePoints, referencePoints);
                if (pointSuffixStart < 0)
                    return false;
            }

            var referenceOrbitSegments = new List<OrbitSegment>();
            RebuildOrbitSegmentsFromTrackSections(tailReferenceTracks, referenceOrbitSegments);
            var sourceOrbitSegments = source.OrbitSegments ?? new List<OrbitSegment>();
            if (sourceOrbitSegments.Count < referenceOrbitSegments.Count)
                return false;
            for (int i = 0; i < referenceOrbitSegments.Count; i++)
            {
                if (!OrbitSegmentEquals(referenceOrbitSegments[i], sourceOrbitSegments[i]))
                    return false;
            }

            int orbitSuffixStart = -1;
            if (sourceOrbitSegments.Count > referenceOrbitSegments.Count)
            {
                orbitSuffixStart = FindSafeOrbitSegmentSuffixStart(
                    sourceOrbitSegments, referenceOrbitSegments);
                if (orbitSuffixStart < 0)
                    return false;
            }

            if (pointSuffixStart < 0 && orbitSuffixStart < 0)
                return false;

            var healedPoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(target.TrackSections, healedPoints);
            if (pointSuffixStart >= 0)
            {
                AppendTrajectoryPointSuffix(healedPoints, sourcePoints, pointSuffixStart);
                if (!TrajectoryPointListIsMonotonicNonDecreasing(healedPoints))
                    return false;
            }

            var healedOrbitSegments = new List<OrbitSegment>();
            RebuildOrbitSegmentsFromTrackSections(target.TrackSections, healedOrbitSegments);
            if (orbitSuffixStart >= 0)
            {
                AppendOrbitSegmentSuffix(healedOrbitSegments, sourceOrbitSegments, orbitSuffixStart);
                if (!OrbitSegmentListIsMonotonicNonDecreasing(healedOrbitSegments))
                    return false;
            }

            target.Points = healedPoints;
            target.OrbitSegments = healedOrbitSegments;
            target.CachedStats = null;
            target.CachedStatsPointCount = 0;
            return true;
        }

        internal static bool ShouldWriteSectionAuthoritativeTrajectory(Recording rec)
        {
            return rec != null
                && HasTrackSectionPayloadMatchingFlatTrajectory(rec, allowRelativeSections: true);
        }

        // SerializeTrajectoryInto always writes the header; a node without it reads the
        // flat path.
        private static bool ShouldReadSectionAuthoritativeTrajectory(ConfigNode sourceNode)
        {
            if (sourceNode == null
                || sourceNode.GetNodes("TRACK_SECTION").Length == 0)
            {
                return false;
            }

            return bool.TryParse(sourceNode.GetValue(SectionAuthoritativeHeaderKey), out bool useSectionAuthoritative)
                && useSectionAuthoritative;
        }

        internal static int RebuildPointsFromTrackSections(List<TrackSection> tracks, List<TrajectoryPoint> points)
        {
            points.Clear();
            if (tracks == null || tracks.Count == 0)
                return 0;

            int dedupedBoundaryCopies = 0;
            for (int t = 0; t < tracks.Count; t++)
            {
                // OrbitalCheckpoint frames are derived samples used for dense playback;
                // they intentionally participate in the flat Points compatibility view.
                if (tracks[t].frames == null)
                    continue;

                for (int i = 0; i < tracks[t].frames.Count; i++)
                {
                    var pt = tracks[t].frames[i];
                    if (points.Count > 0 && TrajectoryPointEquals(points[points.Count - 1], pt))
                    {
                        dedupedBoundaryCopies++;
                        continue;
                    }

                    points.Add(pt);
                }
            }

            return dedupedBoundaryCopies;
        }

        internal static int AppendPointsFromTrackSections(List<TrackSection> tracks, List<TrajectoryPoint> points)
        {
            if (tracks == null || tracks.Count == 0 || points == null)
                return 0;

            var rebuiltPoints = new List<TrajectoryPoint>();
            int dedupedBoundaryCopies = RebuildPointsFromTrackSections(tracks, rebuiltPoints);
            int overlapCopies = FindTrajectoryPointSuffixPrefixOverlap(points, rebuiltPoints);

            // Bug #419 defense-in-depth: monotonicity guard at the flush/stitch boundary.
            // The sampler-level guard in BackgroundRecorder.ApplyTrajectoryPointToRecording
            // is the primary defense, but track-section frames can also reach this flush
            // via other paths (in-memory state rebuilt from disk, legacy sections, test
            // injection). If any rebuilt point's UT regresses below the last existing
            // point's UT, skip it here so save-load never re-materializes a #419 corruption.
            //
            // The background recorder writes every sample to the flat list and the open
            // section in lockstep, so at a flush most rebuilt frames are already in the
            // flat list. The suffix/prefix overlap above cannot see that whenever the
            // sections also hold section-only boundary seeds (#283), so those frames
            // reach this guard. A skipped frame whose UT lies inside the flat list's span
            // is already covered there (an exact duplicate, or a boundary seed between two
            // flat samples) and is reported at Verbose. A frame older than the flat list's
            // first point, or past its last (sections regressing among themselves after this
            // stitch appended a later frame), is a coverage loss and keeps the Warn.
            int nonMonotonicSkipped = 0;
            int skippedDuplicates = 0;
            int skippedInSpan = 0;
            int skippedBeforeStart = 0;
            int skippedAfterEnd = 0;
            int existingCount = points.Count;
            double existingFirstUt = existingCount > 0 ? points[0].ut : double.NaN;
            double existingLastUt = existingCount > 0 ? points[existingCount - 1].ut : double.NaN;
            for (int i = overlapCopies; i < rebuiltPoints.Count; i++)
            {
                var incoming = rebuiltPoints[i];
                if (points.Count > 0 && incoming.ut < points[points.Count - 1].ut)
                {
                    nonMonotonicSkipped++;
                    switch (ClassifySkippedStitchFrame(
                        points, existingCount, existingFirstUt, existingLastUt, incoming.ut))
                    {
                        case SkippedStitchFrameKind.Duplicate: skippedDuplicates++; break;
                        case SkippedStitchFrameKind.InSpan: skippedInSpan++; break;
                        case SkippedStitchFrameKind.AfterEnd: skippedAfterEnd++; break;
                        default: skippedBeforeStart++; break;
                    }
                    continue;
                }
                points.Add(incoming);
            }
            if (nonMonotonicSkipped > 0)
            {
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                double lastUt = points.Count > 0 ? points[points.Count - 1].ut : double.NaN;
                string message =
                    $"AppendPointsFromTrackSections: skipped {nonMonotonicSkipped} non-monotonic frame(s) " +
                    $"at flush stitch (lastPointUT={lastUt.ToString("R", ic)}, " +
                    $"rebuiltCount={rebuiltPoints.Count}, overlapCopies={overlapCopies}, " +
                    $"duplicates={skippedDuplicates}, inSpan={skippedInSpan}, " +
                    $"beforeStart={skippedBeforeStart}, afterEnd={skippedAfterEnd}) — #419";
                if (skippedBeforeStart > 0 || skippedAfterEnd > 0)
                    ParsekLog.Warn("RecordingStore", message);
                else
                    ParsekLog.Verbose("RecordingStore", message);
            }

            return dedupedBoundaryCopies + overlapCopies;
        }

        internal enum SkippedStitchFrameKind
        {
            Duplicate,
            InSpan,
            BeforeStart,
            AfterEnd,
        }

        /// <summary>
        /// Classifies a frame the flush stitch skipped against the flat list as it stood
        /// before the stitch (its first <paramref name="existingCount"/> points, monotonic
        /// non-decreasing in UT): a point at the same UT exists (Duplicate), the UT lies
        /// inside the list's span (InSpan), it is older than the list's first point
        /// (BeforeStart) or newer than its last (AfterEnd: skipped only because this stitch
        /// already appended a later frame). The flat list does not cover the last two.
        /// </summary>
        internal static SkippedStitchFrameKind ClassifySkippedStitchFrame(
            List<TrajectoryPoint> points,
            int existingCount,
            double existingFirstUt,
            double existingLastUt,
            double ut)
        {
            if (points == null || existingCount <= 0 || ut < existingFirstUt)
                return SkippedStitchFrameKind.BeforeStart;
            if (ut > existingLastUt)
                return SkippedStitchFrameKind.AfterEnd;

            int lo = 0;
            int hi = Math.Min(existingCount, points.Count) - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                double midUt = points[mid].ut;
                if (midUt == ut)
                    return SkippedStitchFrameKind.Duplicate;
                if (midUt < ut)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }

            return SkippedStitchFrameKind.InSpan;
        }

        /// <summary>
        /// A section that carries NO authored surface at all: no <c>frames</c>, no
        /// <c>bodyFixedFrames</c>, no <c>checkpoints</c>.
        ///
        /// <para>Every predicate that walks the section list to decide whether the
        /// SECTIONS can stand in for the flat trajectory must SKIP such a section rather
        /// than read it as "payload incomplete": an empty shell says nothing about the
        /// recording's other sections. The recorders no longer persist one
        /// (<see cref="TrackSectionCloseClassifier"/>), so this is defence in depth for
        /// recordings already on disk that carry one - the undock background children
        /// whose Relative anchor-local metres were written as flat lat/lon points
        /// because a single 0.02s empty Absolute section disabled both defences (todo
        /// UNDOCK-BG-CHILD-WRITES-RELATIVE-METRES-AS-FLAT-LAT-LON).</para>
        /// </summary>
        internal static bool IsPayloadFreeTrackSection(TrackSection section)
        {
            return (section.frames == null || section.frames.Count == 0)
                && (section.bodyFixedFrames == null || section.bodyFixedFrames.Count == 0)
                && (section.checkpoints == null || section.checkpoints.Count == 0);
        }

        internal static bool HasCompleteTrackSectionPayloadForFlatSync(
            List<TrackSection> tracks,
            bool allowRelativeSections = false)
        {
            if (tracks == null || tracks.Count == 0)
                return false;

            bool sawPayload = false;
            for (int i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];

                // An empty shell contributes nothing and blocks nothing: skip it instead
                // of failing the whole recording. If EVERY section is payload-free,
                // sawPayload stays false and the method still answers "no payload".
                if (IsPayloadFreeTrackSection(track))
                    continue;

                switch (track.referenceFrame)
                {
                    case ReferenceFrame.Absolute:
                        if (track.frames == null || track.frames.Count == 0)
                            return false;
                        sawPayload = true;
                        break;

                    case ReferenceFrame.Relative:
                        if (!allowRelativeSections)
                            return false;
                        if (track.frames == null || track.frames.Count == 0)
                            return false;
                        sawPayload = true;
                        break;

                    case ReferenceFrame.OrbitalCheckpoint:
                        if (track.checkpoints == null || track.checkpoints.Count == 0)
                            return false;
                        sawPayload = true;
                        break;
                }
            }

            return sawPayload;
        }

        internal static bool TrySyncFlatTrajectoryFromTrackSections(
            Recording rec,
            bool allowRelativeSections = false)
        {
            if (rec == null
                || !HasCompleteTrackSectionPayloadForFlatSync(rec.TrackSections, allowRelativeSections))
            {
                return false;
            }

            RebuildPointsFromTrackSections(rec.TrackSections, rec.Points);
            RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, rec.OrbitSegments);
            rec.CachedStats = null;
            rec.CachedStatsPointCount = 0;
            return true;
        }

        private const double PredictedTailUtTolerance = 1e-6;

        /// <summary>
        /// Rebuilds <paramref name="target"/>'s flat lists from its TrackSections and appends
        /// the finalizer's predicted orbit tail from <paramref name="source"/>'s flat orbit list:
        /// the trailing run of <c>isPredicted</c> segments that start at or after the end of the
        /// recorded (non-<see cref="TrackSectionSource.Predicted"/>) section payload. Predicted
        /// segments live only in the flat list (the checkpoint bridge never wraps them), so a
        /// plain section rebuild drops them. Unlike
        /// <see cref="TrySyncFlatTrajectoryFromTrackSectionsPreservingFlatTail"/> this does not
        /// require the source's flat points to match the sections sample for sample, so a flat
        /// list that opens with a sample its first section does not hold (an equal-UT body seam,
        /// an interpolated split boundary) or misses one the section does hold (a section whose
        /// first frame precedes its start) still keeps the tail. Returns false, changing
        /// nothing, when there is no such tail or the sections carry no complete payload.
        /// </summary>
        internal static bool TrySyncFlatTrajectoryFromTrackSectionsPreservingPredictedOrbitTail(
            Recording target,
            Recording source,
            bool allowRelativeSections,
            out int preservedTailCount)
        {
            preservedTailCount = 0;
            if (target == null
                || source?.OrbitSegments == null
                || source.OrbitSegments.Count == 0
                || !HasCompleteTrackSectionPayloadForFlatSync(target.TrackSections, allowRelativeSections))
            {
                return false;
            }

            // The tail starts where the recorded payload ends. A predicted descent section is
            // itself part of the predicted ending, so it does not raise the floor.
            double floorUT = double.NegativeInfinity;
            for (int i = 0; i < target.TrackSections.Count; i++)
            {
                TrackSection section = target.TrackSections[i];
                if (section.source == TrackSectionSource.Predicted || IsPayloadFreeTrackSection(section))
                    continue;
                if (section.frames != null && section.frames.Count > 0)
                    floorUT = Math.Max(floorUT, section.frames[section.frames.Count - 1].ut);
                if (section.checkpoints != null)
                {
                    for (int c = 0; c < section.checkpoints.Count; c++)
                    {
                        if (!section.checkpoints[c].isPredicted)
                            floorUT = Math.Max(floorUT, section.checkpoints[c].endUT);
                    }
                }
            }
            if (double.IsNegativeInfinity(floorUT))
                return false;

            List<OrbitSegment> sourceSegments = source.OrbitSegments;
            int tailStart = sourceSegments.Count;
            while (tailStart > 0 && sourceSegments[tailStart - 1].isPredicted)
                tailStart--;
            while (tailStart < sourceSegments.Count
                && sourceSegments[tailStart].startUT < floorUT - PredictedTailUtTolerance)
            {
                tailStart++;
            }
            if (tailStart >= sourceSegments.Count)
                return false;

            var rebuiltPoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(target.TrackSections, rebuiltPoints);
            var rebuiltOrbitSegments = new List<OrbitSegment>();
            RebuildOrbitSegmentsFromTrackSections(target.TrackSections, rebuiltOrbitSegments);

            var mergedOrbitSegments = new List<OrbitSegment>(rebuiltOrbitSegments);
            for (int i = tailStart; i < sourceSegments.Count; i++)
            {
                OrbitSegment segment = sourceSegments[i];
                bool alreadyOwned = false;
                for (int r = 0; r < rebuiltOrbitSegments.Count; r++)
                {
                    if (OrbitSegmentEquals(rebuiltOrbitSegments[r], segment))
                    {
                        alreadyOwned = true;
                        break;
                    }
                }
                if (alreadyOwned)
                    continue;
                mergedOrbitSegments.Add(segment);
                preservedTailCount++;
            }
            if (preservedTailCount == 0 || !OrbitSegmentListIsMonotonicNonDecreasing(mergedOrbitSegments))
            {
                preservedTailCount = 0;
                return false;
            }

            target.Points = rebuiltPoints;
            target.OrbitSegments = mergedOrbitSegments;
            target.CachedStats = null;
            target.CachedStatsPointCount = 0;
            return true;
        }

        /// <summary>
        /// Rebuilds a malformed flat fallback trajectory (POINT list / top-level
        /// ORBIT_SEGMENT list) from the recording's TrackSections.
        /// </summary>
        /// <param name="markDirty">
        /// <c>true</c> is the default and has NO production caller: both shipped callers
        /// are the READ paths named below and both pass <c>false</c>. The default is kept
        /// for a future WRITE-side or repair caller, where the heal WOULD be a mutation
        /// the recording owns, so the sidecar must be rewritten and its
        /// <see cref="Recording.SidecarEpoch"/> advanced with it. Until such a caller
        /// exists the default is exercised only by tests, which use it to show that a
        /// non-read caller still dirties.
        ///
        /// <para><c>false</c> for the two READ paths
        /// (<see cref="TrajectorySidecarBinary.Read"/> and
        /// <see cref="DeserializeTrajectoryFrom"/>). Reading a file must not rewrite it:
        /// the read-path contract is normalize-on-rewrite - "files no flow dirties stay
        /// byte-identical" - and the flat POINT list this heals is DERIVED from the
        /// sections, re-derived on every read and re-derived again on the write side by
        /// <see cref="GetFlatFallbackPointsForWrite"/>, so persisting it buys nothing.
        /// It costs, though: a dirtied recording is rewritten and its
        /// <see cref="Recording.SidecarEpoch"/> advances at the next <c>OnSave</c>
        /// (directly, or deferred there by the load-time <c>FlushDirtyFiles</c>), and
        /// <see cref="Parsek.Logistics.RouteSourceRef.SidecarEpoch"/> is a route's
        /// proof-of-source field - so every committed route whose member recording
        /// healed on load parked in
        /// <see cref="Parsek.Logistics.RouteStatus.SourceChanged"/> with
        /// <c>reason=SourceChanged/sidecar-epoch-drift</c>, permanently (design 7.4
        /// forbids auto-recovery from SourceChanged), even though no witnessed proof
        /// datum moved. See todo
        /// ROUTE-SOURCECHANGED-AT-LOAD-AFTER-SIDECAR-EPOCH-DRIFT.</para>
        /// </param>
        internal static bool TryHealMalformedFlatFallbackTrajectoryFromTrackSections(
            Recording rec,
            bool allowRelativeSections = false,
            bool markDirty = true)
        {
            if (rec == null)
                return false;

            List<TrajectoryPoint> points = rec.Points;
            List<OrbitSegment> orbitSegments = rec.OrbitSegments;
            if (!TryHealMalformedFlatFallbackListsFromTrackSections(
                    rec.TrackSections, ref points, ref orbitSegments, allowRelativeSections))
            {
                return false;
            }

            rec.Points = points;
            rec.OrbitSegments = orbitSegments;
            ApplyFlatFallbackHealSideEffects(rec, markDirty, rec.Points.Count);
            return true;
        }

        /// <summary>
        /// List-level core of
        /// <see cref="TryHealMalformedFlatFallbackTrajectoryFromTrackSections"/>: returns
        /// whether it healed. A healed list is handed back as a NEW list through
        /// <paramref name="points"/> / <paramref name="orbitSegments"/>; a list that did
        /// not heal is left as passed (same instance), and no list passed in is mutated.
        /// It touches no recording state and logs nothing.
        /// </summary>
        internal static bool TryHealMalformedFlatFallbackListsFromTrackSections(
            List<TrackSection> tracks,
            ref List<TrajectoryPoint> points,
            ref List<OrbitSegment> orbitSegments,
            bool allowRelativeSections = false)
        {
            if (!HasCompleteTrackSectionPayloadForFlatSync(tracks, allowRelativeSections))
                return false;

            bool healedPoints = TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(
                    tracks,
                    points,
                    out List<TrajectoryPoint> safeRelativePoints)
                && !TrajectoryPointListsEqual(safeRelativePoints, points);
            if (healedPoints)
                points = safeRelativePoints;
            else
                healedPoints = TryHealMalformedFlatFallbackPointsFromTrackSections(tracks, ref points);

            bool healedOrbitSegments = TryHealMalformedFlatFallbackOrbitSegmentsFromTrackSections(
                tracks, ref orbitSegments);
            return healedPoints || healedOrbitSegments;
        }

        /// <summary>
        /// The <see cref="Recording"/> side of a flat-fallback heal, run after the healed
        /// lists are assigned: the stats cache reset, then either
        /// <see cref="Recording.MarkFilesDirty"/> or (read path) the label-cache
        /// invalidation plus the "healed in memory only" Verbose line.
        /// <paramref name="healedPointCount"/> is the point count that line reports: the
        /// healed list's count, which the binary read path passes explicitly because its
        /// decode has already dropped non-monotonic points from the list by then.
        /// </summary>
        internal static void ApplyFlatFallbackHealSideEffects(Recording rec, bool markDirty, int healedPointCount)
        {
            rec.CachedStats = null;
            rec.CachedStatsPointCount = 0;
            if (markDirty)
            {
                rec.MarkFilesDirty();
            }
            else
            {
                // The point list changed, so the derived label caches keyed on it are
                // stale even though the FILE is not. MarkFilesDirty does this as a side
                // effect; the read path needs the invalidation without the dirty flag.
                rec.InvalidateSegmentBodyDisplayLabelCache();
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Verbose("RecordingStore",
                        $"TryHealMalformedFlatFallbackTrajectory: recording={rec.RecordingId} " +
                        "healed in memory only, sidecar left byte-identical " +
                        "(loadTimeHealKeepsSidecarEpoch) points=" +
                        $"{healedPointCount} orbitSegments={rec.OrbitSegments.Count} " +
                        $"sidecarEpoch={rec.SidecarEpoch}");
                }
            }
        }

        internal static List<TrajectoryPoint> GetFlatFallbackPointsForWrite(Recording rec)
        {
            if (TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(rec, out List<TrajectoryPoint> points))
                return points;

            return rec?.Points;
        }

        internal static bool TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(
            Recording rec,
            out List<TrajectoryPoint> points)
        {
            return TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(
                rec?.TrackSections, rec?.Points, out points);
        }

        /// <summary>
        /// List-level core of
        /// <see cref="TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(Recording, out List{TrajectoryPoint})"/>:
        /// <paramref name="flatPoints"/> is the flat POINT list whose samples outside the
        /// frame sections form the tail; it is read, never changed.
        /// </summary>
        internal static bool TryBuildBodyFixedPrimaryFlatPointsForRelativeSections(
            List<TrackSection> tracks,
            List<TrajectoryPoint> flatPoints,
            out List<TrajectoryPoint> points)
        {
            points = new List<TrajectoryPoint>();
            if (tracks == null || tracks.Count == 0)
                return false;

            bool sawRelativeSection = false;
            for (int t = 0; t < tracks.Count; t++)
            {
                TrackSection section = tracks[t];

                // A payload-free section is "no payload HERE", not "this recording's
                // payload is incomplete": skip it. Bailing on one made the safe
                // body-fixed substitution unavailable for the whole recording, which is
                // how a Relative section's anchor-local metres reached the flat POINT
                // list (archived todo UNDOCK-BG-CHILD-WRITES-RELATIVE-METRES-AS-FLAT-LAT-LON).
                // A Relative section that HAS frames but no bodyFixedFrames is a
                // genuinely incomplete substitution and still returns false below.
                if (IsPayloadFreeTrackSection(section))
                    continue;

                List<TrajectoryPoint> sectionPoints = null;
                switch (section.referenceFrame)
                {
                    case ReferenceFrame.Absolute:
                        sectionPoints = section.frames;
                        break;

                    case ReferenceFrame.Relative:
                        sawRelativeSection = true;
                        sectionPoints = section.bodyFixedFrames;
                        break;

                    case ReferenceFrame.OrbitalCheckpoint:
                        sectionPoints = section.frames;
                        break;
                }

                if (section.referenceFrame == ReferenceFrame.Absolute
                    || section.referenceFrame == ReferenceFrame.Relative)
                {
                    if (sectionPoints == null || sectionPoints.Count == 0)
                        return false;
                }

                AppendDedupedTrajectoryPoints(points, sectionPoints);
            }

            if (!sawRelativeSection || points.Count == 0)
                return false;

            if (!AppendSafeFlatFallbackTailOutsideFrameSections(tracks, flatPoints, points))
                return false;

            return TrajectoryPointListIsMonotonicNonDecreasing(points);
        }

        private static bool AppendSafeFlatFallbackTailOutsideFrameSections(
            List<TrackSection> tracks,
            List<TrajectoryPoint> flatPoints,
            List<TrajectoryPoint> points)
        {
            if (flatPoints == null || flatPoints.Count == 0 || points == null || points.Count == 0)
                return true;

            FrameTrackSectionCoverage(tracks, out List<double> starts, out List<double> ends);
            for (int i = 0; i < flatPoints.Count; i++)
            {
                TrajectoryPoint point = flatPoints[i];
                if (CoversUT(starts, ends, point.ut))
                    continue;

                if (points.Count > 0)
                {
                    TrajectoryPoint previous = points[points.Count - 1];
                    if (point.ut < previous.ut)
                        continue;
                    if (point.ut == previous.ut && !TrajectoryPointEquals(point, previous))
                        continue;
                    if (TrajectoryPointEquals(point, previous))
                        continue;
                }

                points.Add(point);
            }

            return TrajectoryPointListIsMonotonicNonDecreasing(points);
        }

        // The spans of the frame sections, in order of time and joined where they share a time, so a
        // point is held against them with one binary search instead of a walk over every section.
        private static void FrameTrackSectionCoverage(
            List<TrackSection> tracks, out List<double> starts, out List<double> ends)
        {
            starts = new List<double>();
            ends = new List<double>();
            if (tracks == null)
                return;

            const double epsilon = 1e-6;
            var spans = new List<KeyValuePair<double, double>>();
            for (int i = 0; i < tracks.Count; i++)
            {
                TrackSection section = tracks[i];
                if (section.referenceFrame != ReferenceFrame.Absolute
                    && section.referenceFrame != ReferenceFrame.Relative)
                {
                    continue;
                }

                // Same reading as the two predicates above: an empty shell covers no UT,
                // so a flat tail point inside its declared span is NOT already carried by
                // a section and must not be dropped from the safe fallback list.
                if (IsPayloadFreeTrackSection(section))
                    continue;

                double start = section.startUT - epsilon;
                double end = section.endUT + epsilon;
                // False for a span that ends before it starts and for a time that is not a number.
                if (end >= start)
                    spans.Add(new KeyValuePair<double, double>(start, end));
            }

            spans.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < spans.Count; i++)
            {
                int last = ends.Count - 1;
                if (last >= 0 && spans[i].Key <= ends[last])
                {
                    ends[last] = Math.Max(ends[last], spans[i].Value);
                    continue;
                }
                starts.Add(spans[i].Key);
                ends.Add(spans[i].Value);
            }
        }

        private static bool CoversUT(List<double> starts, List<double> ends, double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                return false;

            int at = starts.BinarySearch(ut);
            if (at < 0)
                at = ~at - 1;
            return at >= 0 && ut <= ends[at];
        }

        // #378: warn-threshold for the exact-match rebuild-and-compare check.
        // 5ms is conservative given the check runs once per recording per save.
        private const double FlatTrajectoryExactMatchWarnMs = 5.0;

        private static bool FlatTrajectoryExactlyMatchesTrackSectionPayload(
            List<TrackSection> tracks,
            List<TrajectoryPoint> points,
            List<OrbitSegment> orbitSegments,
            string recordingId)
        {
            var sw = Stopwatch.StartNew();
            var rebuiltPoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(tracks, rebuiltPoints);
            bool pointsEqual = TrajectoryPointListsEqual(rebuiltPoints, points);

            bool orbitSegmentsEqual = false;
            List<OrbitSegment> rebuiltOrbitSegments = null;
            if (pointsEqual)
            {
                rebuiltOrbitSegments = new List<OrbitSegment>();
                RebuildOrbitSegmentsFromTrackSections(tracks, rebuiltOrbitSegments);
                orbitSegmentsEqual = OrbitSegmentListsEqual(rebuiltOrbitSegments, orbitSegments);
            }

            sw.Stop();
            double elapsedMs = sw.Elapsed.TotalMilliseconds;
            if (elapsedMs >= FlatTrajectoryExactMatchWarnMs && !RecordingStore.SuppressLogging)
            {
                int pointCount = points != null ? points.Count : 0;
                int orbitCount = orbitSegments != null ? orbitSegments.Count : 0;
                int sectionCount = tracks != null ? tracks.Count : 0;
                ParsekLog.WarnRateLimited(
                    "RecordingStore",
                    "flat-section-exact-match-slow:" + recordingId,
                    $"FlatTrajectoryExactlyMatchesTrackSectionPayload slow: " +
                    $"recId={recordingId} points={pointCount} orbits={orbitCount} " +
                    $"sections={sectionCount} elapsedMs={elapsedMs.ToString("F2", CultureInfo.InvariantCulture)}");
            }

            return pointsEqual && orbitSegmentsEqual;
        }

        // Replaces `points` with a new list only when it heals; otherwise leaves it as passed.
        private static bool TryHealMalformedFlatFallbackPointsFromTrackSections(
            List<TrackSection> tracks,
            ref List<TrajectoryPoint> points)
        {
            if (points == null || points.Count == 0)
                return false;

            var rebuiltPoints = new List<TrajectoryPoint>();
            RebuildPointsFromTrackSections(tracks, rebuiltPoints);
            if (rebuiltPoints.Count == 0 || points.Count < rebuiltPoints.Count)
                return false;

            for (int i = 0; i < rebuiltPoints.Count; i++)
            {
                if (!TrajectoryPointEquals(rebuiltPoints[i], points[i]))
                    return false;
            }

            int suffixStart = FindSafeTrajectoryPointSuffixStart(points, rebuiltPoints);
            if (suffixStart < 0)
                return false;

            var healedPoints = new List<TrajectoryPoint>(rebuiltPoints);
            AppendTrajectoryPointSuffix(healedPoints, points, suffixStart);
            if (!TrajectoryPointListIsMonotonicNonDecreasing(healedPoints)
                || TrajectoryPointListsEqual(healedPoints, points))
            {
                return false;
            }

            points = healedPoints;
            return true;
        }

        // Replaces `orbitSegments` with a new list only when it heals; otherwise leaves it as passed.
        private static bool TryHealMalformedFlatFallbackOrbitSegmentsFromTrackSections(
            List<TrackSection> tracks,
            ref List<OrbitSegment> orbitSegments)
        {
            if (orbitSegments == null || orbitSegments.Count == 0)
                return false;

            var rebuiltOrbitSegments = new List<OrbitSegment>();
            RebuildOrbitSegmentsFromTrackSections(tracks, rebuiltOrbitSegments);
            if (rebuiltOrbitSegments.Count == 0 || orbitSegments.Count < rebuiltOrbitSegments.Count)
                return false;

            int flatIndex = 0;
            for (int i = 0; i < rebuiltOrbitSegments.Count; i++)
            {
                int matchIndex = -1;
                while (flatIndex < orbitSegments.Count)
                {
                    OrbitSegment flat = orbitSegments[flatIndex];
                    OrbitSegment rebuilt = rebuiltOrbitSegments[i];
                    if (OrbitSegmentEquals(flat, rebuilt))
                    {
                        matchIndex = flatIndex;
                        break;
                    }

                    if (flat.startUT <= rebuilt.startUT)
                    {
                        flatIndex++;
                        continue;
                    }

                    return false;
                }

                if (matchIndex < 0)
                    return false;

                flatIndex = matchIndex + 1;
            }

            if (!OrbitSegmentSuffixIsMonotonicNonDecreasing(orbitSegments, flatIndex))
                return false;

            var healedOrbitSegments = new List<OrbitSegment>(rebuiltOrbitSegments);
            AppendOrbitSegmentSuffix(healedOrbitSegments, orbitSegments, flatIndex);
            if (!OrbitSegmentListIsMonotonicNonDecreasing(healedOrbitSegments)
                || OrbitSegmentListsEqual(healedOrbitSegments, orbitSegments))
            {
                return false;
            }

            orbitSegments = healedOrbitSegments;
            return true;
        }

        private static bool TrajectoryPointListsEqual(List<TrajectoryPoint> a, List<TrajectoryPoint> b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null || a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (!TrajectoryPointEquals(a[i], b[i]))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Bug #419-class load-time defense-in-depth: drops any trajectory point
        /// whose UT regresses below the last kept point's UT, preserving the
        /// monotonically-non-decreasing invariant that
        /// <c>CommittedRecordingsHaveValidData</c> checks. Mirrors the flush-time
        /// guard in <see cref="AppendPointsFromTrackSections"/> but operates on the
        /// final flat <c>rec.Points</c> view at load, so a recording persisted before
        /// the foreground recorder gained its monotonicity guard (a sub-1s stale-UT
        /// seam point) loads clean instead of failing the invariant on every scene.
        /// Equal UTs are kept (boundary seeds). Returns the number of points dropped.
        /// Not version-gated — it enforces a universal invariant, not a format migration.
        /// </summary>
        internal static int DropNonMonotonicTrajectoryPoints(List<TrajectoryPoint> points)
        {
            if (points == null || points.Count < 2)
                return 0;

            int writeIdx = 1;
            int dropped = 0;
            double lastKeptUT = points[0].ut;
            for (int readIdx = 1; readIdx < points.Count; readIdx++)
            {
                if (points[readIdx].ut < lastKeptUT)
                {
                    dropped++;
                    continue;
                }
                points[writeIdx] = points[readIdx];
                lastKeptUT = points[readIdx].ut;
                writeIdx++;
            }
            if (dropped > 0)
                points.RemoveRange(writeIdx, points.Count - writeIdx);
            return dropped;
        }

        /// <summary><see cref="DropNonMonotonicTrajectoryPoints"/> on a list just read from a
        /// recording's file, noted for the load's summary line.</summary>
        internal static void DropBackwardPointsAfterRead(Recording rec, string reader)
        {
            int dropped = DropNonMonotonicTrajectoryPoints(rec.Points);
            if (dropped > 0 && !RecordingStore.SuppressLogging)
                BackwardPointRepair.Note(rec.RecordingId, reader, dropped);
        }

        private static bool TrajectoryPointListIsMonotonicNonDecreasing(
            List<TrajectoryPoint> points,
            int startIndex = 1)
        {
            if (points == null)
                return true;

            int firstIndexToCheck = Math.Max(1, startIndex);
            for (int i = firstIndexToCheck; i < points.Count; i++)
            {
                if (points[i].ut < points[i - 1].ut)
                    return false;
            }

            return true;
        }

        private static bool OrbitSegmentListsEqual(List<OrbitSegment> a, List<OrbitSegment> b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null || a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (!OrbitSegmentEquals(a[i], b[i]))
                    return false;
            }

            return true;
        }

        private static bool OrbitSegmentListIsMonotonicNonDecreasing(
            List<OrbitSegment> orbitSegments,
            int startIndex = 1)
        {
            if (orbitSegments == null)
                return true;

            int firstIndexToCheck = Math.Max(1, startIndex);
            for (int i = firstIndexToCheck; i < orbitSegments.Count; i++)
            {
                if (orbitSegments[i].startUT < orbitSegments[i - 1].startUT)
                    return false;
            }

            return true;
        }

        internal static int RebuildOrbitSegmentsFromTrackSections(List<TrackSection> tracks, List<OrbitSegment> orbitSegments)
        {
            orbitSegments.Clear();
            if (tracks == null || tracks.Count == 0)
                return 0;

            int dedupedCopies = 0;
            for (int t = 0; t < tracks.Count; t++)
            {
                if (tracks[t].referenceFrame != ReferenceFrame.OrbitalCheckpoint || tracks[t].checkpoints == null)
                    continue;

                for (int i = 0; i < tracks[t].checkpoints.Count; i++)
                {
                    var seg = tracks[t].checkpoints[i];
                    if (orbitSegments.Count > 0 && OrbitSegmentEquals(orbitSegments[orbitSegments.Count - 1], seg))
                    {
                        dedupedCopies++;
                        continue;
                    }

                    orbitSegments.Add(seg);
                }
            }

            return dedupedCopies;
        }

        internal static int AppendOrbitSegmentsFromTrackSections(List<TrackSection> tracks, List<OrbitSegment> orbitSegments)
        {
            if (tracks == null || tracks.Count == 0 || orbitSegments == null)
                return 0;

            var rebuiltOrbitSegments = new List<OrbitSegment>();
            int dedupedCopies = RebuildOrbitSegmentsFromTrackSections(tracks, rebuiltOrbitSegments);
            int overlapCopies = FindOrbitSegmentSuffixPrefixOverlap(orbitSegments, rebuiltOrbitSegments);
            for (int i = overlapCopies; i < rebuiltOrbitSegments.Count; i++)
                orbitSegments.Add(rebuiltOrbitSegments[i]);

            return dedupedCopies + overlapCopies;
        }

        private static int FindTrajectoryPointSuffixPrefixOverlap(
            List<TrajectoryPoint> existing,
            List<TrajectoryPoint> incoming)
        {
            if (existing == null || incoming == null || existing.Count == 0 || incoming.Count == 0)
                return 0;

            int maxOverlap = Math.Min(existing.Count, incoming.Count);
            for (int overlap = maxOverlap; overlap > 0; overlap--)
            {
                bool matches = true;
                int existingStart = existing.Count - overlap;
                for (int i = 0; i < overlap; i++)
                {
                    if (!TrajectoryPointEquals(existing[existingStart + i], incoming[i]))
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                    return overlap;
            }

            return 0;
        }

        private static int FindSafeTrajectoryPointSuffixStart(
            List<TrajectoryPoint> flatPoints,
            List<TrajectoryPoint> rebuiltPoints)
        {
            if (flatPoints == null
                || rebuiltPoints == null
                || rebuiltPoints.Count == 0
                || flatPoints.Count < rebuiltPoints.Count)
            {
                return -1;
            }

            double minUt = rebuiltPoints[rebuiltPoints.Count - 1].ut;
            // The points from here on never step back in time, those from any earlier one do.
            int ordered = flatPoints.Count - 1;
            while (ordered > rebuiltPoints.Count && !(flatPoints[ordered].ut < flatPoints[ordered - 1].ut))
                ordered--;
            for (int start = Math.Max(ordered, rebuiltPoints.Count); start < flatPoints.Count; start++)
            {
                if (flatPoints[start].ut < minUt)
                    continue;

                if (flatPoints[start].ut == minUt
                    && !TrajectoryPointEquals(flatPoints[start], rebuiltPoints[rebuiltPoints.Count - 1]))
                {
                    continue;
                }

                return start;
            }

            return -1;
        }

        private static int FindOrbitSegmentSuffixPrefixOverlap(
            List<OrbitSegment> existing,
            List<OrbitSegment> incoming)
        {
            if (existing == null || incoming == null || existing.Count == 0 || incoming.Count == 0)
                return 0;

            int maxOverlap = Math.Min(existing.Count, incoming.Count);
            for (int overlap = maxOverlap; overlap > 0; overlap--)
            {
                bool matches = true;
                int existingStart = existing.Count - overlap;
                for (int i = 0; i < overlap; i++)
                {
                    if (!OrbitSegmentEquals(existing[existingStart + i], incoming[i]))
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                    return overlap;
            }

            return 0;
        }

        private static int FindSafeOrbitSegmentSuffixStart(
            List<OrbitSegment> flatOrbitSegments,
            List<OrbitSegment> rebuiltOrbitSegments)
        {
            if (flatOrbitSegments == null
                || rebuiltOrbitSegments == null
                || flatOrbitSegments.Count < rebuiltOrbitSegments.Count)
            {
                return -1;
            }

            if (rebuiltOrbitSegments.Count == 0)
                return OrbitSegmentSuffixIsMonotonicNonDecreasing(flatOrbitSegments, 0)
                    ? 0
                    : -1;

            double minStartUT = rebuiltOrbitSegments[rebuiltOrbitSegments.Count - 1].startUT;
            for (int start = rebuiltOrbitSegments.Count; start < flatOrbitSegments.Count; start++)
            {
                if (flatOrbitSegments[start].startUT < minStartUT)
                    continue;

                if (start == rebuiltOrbitSegments.Count)
                {
                    if (!OrbitSegmentSuffixIsMonotonicNonDecreasing(flatOrbitSegments, start))
                        continue;
                    return start;
                }

                if (flatOrbitSegments[start].startUT == minStartUT
                    && !OrbitSegmentEquals(flatOrbitSegments[start], rebuiltOrbitSegments[rebuiltOrbitSegments.Count - 1]))
                {
                    continue;
                }

                if (!OrbitSegmentSuffixIsMonotonicNonDecreasing(flatOrbitSegments, start))
                    continue;

                return start;
            }

            return -1;
        }

        private static bool OrbitSegmentSuffixIsMonotonicNonDecreasing(
            List<OrbitSegment> orbitSegments,
            int startIndex)
        {
            if (orbitSegments == null || startIndex >= orbitSegments.Count)
                return true;

            double previousStartUT = orbitSegments[startIndex].startUT;
            for (int i = startIndex + 1; i < orbitSegments.Count; i++)
            {
                if (orbitSegments[i].startUT < previousStartUT)
                    return false;
                previousStartUT = orbitSegments[i].startUT;
            }

            return true;
        }

        private static void AppendTrajectoryPointSuffix(
            List<TrajectoryPoint> target,
            List<TrajectoryPoint> source,
            int startIndex)
        {
            for (int i = startIndex; i < source.Count; i++)
            {
                if (target.Count > 0 && TrajectoryPointEquals(target[target.Count - 1], source[i]))
                    continue;
                target.Add(source[i]);
            }
        }

        private static void AppendDedupedTrajectoryPoints(
            List<TrajectoryPoint> target,
            List<TrajectoryPoint> source)
        {
            if (target == null || source == null)
                return;

            for (int i = 0; i < source.Count; i++)
            {
                if (target.Count > 0 && TrajectoryPointEquals(target[target.Count - 1], source[i]))
                    continue;
                target.Add(source[i]);
            }
        }

        private static void AppendOrbitSegmentSuffix(
            List<OrbitSegment> target,
            List<OrbitSegment> source,
            int startIndex)
        {
            for (int i = startIndex; i < source.Count; i++)
            {
                if (target.Count > 0 && OrbitSegmentEquals(target[target.Count - 1], source[i]))
                    continue;
                target.Add(source[i]);
            }
        }

        private static bool TrajectoryPointEquals(TrajectoryPoint a, TrajectoryPoint b)
        {
            return a.ut == b.ut
                && a.latitude == b.latitude
                && a.longitude == b.longitude
                && a.altitude == b.altitude
                && a.rotation.x == b.rotation.x
                && a.rotation.y == b.rotation.y
                && a.rotation.z == b.rotation.z
                && a.rotation.w == b.rotation.w
                && a.velocity.x == b.velocity.x
                && a.velocity.y == b.velocity.y
                && a.velocity.z == b.velocity.z
                && a.bodyName == b.bodyName
                && a.funds == b.funds
                && a.science == b.science
                && a.reputation == b.reputation;
        }

        private static bool OrbitSegmentEquals(OrbitSegment a, OrbitSegment b)
        {
            return a.startUT == b.startUT
                && a.endUT == b.endUT
                && a.inclination == b.inclination
                && a.eccentricity == b.eccentricity
                && a.semiMajorAxis == b.semiMajorAxis
                && a.longitudeOfAscendingNode == b.longitudeOfAscendingNode
                && a.argumentOfPeriapsis == b.argumentOfPeriapsis
                && a.meanAnomalyAtEpoch == b.meanAnomalyAtEpoch
                && a.epoch == b.epoch
                && a.bodyName == b.bodyName
                && a.isPredicted == b.isPredicted
                && a.orbitalFrameRotation.x == b.orbitalFrameRotation.x
                && a.orbitalFrameRotation.y == b.orbitalFrameRotation.y
                && a.orbitalFrameRotation.z == b.orbitalFrameRotation.z
                && a.orbitalFrameRotation.w == b.orbitalFrameRotation.w
                && a.angularVelocity.x == b.angularVelocity.x
                && a.angularVelocity.y == b.angularVelocity.y
                && a.angularVelocity.z == b.angularVelocity.z;
        }

        internal static void SerializeTrajectoryInto(ConfigNode targetNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;
            EnsureTrajectoryHeader(targetNode, rec);
            if (rec != null)
            {
                RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec,
                    markDirty: false,
                    context: "TrajectoryTextSidecarCodec.SerializeTrajectoryInto");
            }
            bool useSectionAuthoritative = ShouldWriteSectionAuthoritativeTrajectory(rec);
            if (rec != null)
                SetSectionAuthoritativeHeader(targetNode, useSectionAuthoritative);
            List<TrajectoryPoint> flatFallbackPoints = useSectionAuthoritative
                ? null
                : GetFlatFallbackPointsForWrite(rec);
            bool wroteSafeRelativeFlatFallback =
                flatFallbackPoints != null && !ReferenceEquals(flatFallbackPoints, rec.Points);

            if (!useSectionAuthoritative)
            {
                for (int i = 0; i < flatFallbackPoints.Count; i++)
                    SerializePoint(targetNode, flatFallbackPoints[i], ic);

                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                    SerializeOrbitSegment(targetNode, rec.OrbitSegments[s], ic);
            }
            else
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Verbose("RecordingStore",
                        $"SerializeTrajectoryInto: recording={rec.RecordingId} version={rec.RecordingFormatVersion} " +
                        $"using section-authoritative path sections={rec.TrackSections.Count} " +
                        $"skippedTopLevelPoints={rec.Points.Count} skippedTopLevelOrbitSegments={rec.OrbitSegments.Count}");
                }
            }

            for (int pe = 0; pe < rec.PartEvents.Count; pe++)
            {
                var evt = rec.PartEvents[pe];
                ConfigNode evtNode = targetNode.AddNode("PART_EVENT");
                evtNode.AddValue("ut", evt.ut.ToString("R", ic));
                evtNode.AddValue("pid", evt.partPersistentId.ToString(ic));
                evtNode.AddValue("type", ((int)evt.eventType).ToString(ic));
                evtNode.AddValue("part", evt.partName ?? "");
                evtNode.AddValue("value", evt.value.ToString("R", ic));
                evtNode.AddValue("midx", evt.moduleIndex.ToString(ic));
            }

            for (int fe = 0; fe < rec.FlagEvents.Count; fe++)
            {
                var evt = rec.FlagEvents[fe];
                ConfigNode feNode = targetNode.AddNode("FLAG_EVENT");
                feNode.AddValue("ut", evt.ut.ToString("R", ic));
                feNode.AddValue("name", evt.flagSiteName ?? "");
                feNode.AddValue("placedBy", evt.placedBy ?? "");
                feNode.AddValue("plaqueText", evt.plaqueText ?? "");
                feNode.AddValue("flagURL", evt.flagURL ?? "");
                feNode.AddValue("lat", evt.latitude.ToString("R", ic));
                feNode.AddValue("lon", evt.longitude.ToString("R", ic));
                feNode.AddValue("alt", evt.altitude.ToString("R", ic));
                feNode.AddValue("rotX", evt.rotX.ToString("R", ic));
                feNode.AddValue("rotY", evt.rotY.ToString("R", ic));
                feNode.AddValue("rotZ", evt.rotZ.ToString("R", ic));
                feNode.AddValue("rotW", evt.rotW.ToString("R", ic));
                feNode.AddValue("body", evt.bodyName ?? "Kerbin");
            }

            SerializeSegmentEvents(targetNode, rec.SegmentEvents);

            // Serialize track sections (new recording system)
            if (rec.TrackSections != null && rec.TrackSections.Count > 0)
                SerializeTrackSections(targetNode, rec.TrackSections);

            if (!useSectionAuthoritative)
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Verbose("RecordingStore",
                        $"SerializeTrajectoryInto: recording={rec.RecordingId} version={rec.RecordingFormatVersion} " +
                        $"used flat fallback path points={flatFallbackPoints.Count} originalPoints={rec.Points.Count} " +
                        $"safeRelativeFlatFallback={wroteSafeRelativeFlatFallback} orbitSegments={rec.OrbitSegments.Count} " +
                        $"trackSections={rec.TrackSections?.Count ?? 0}");
                }
            }
        }

        internal static void DeserializeTrajectoryFrom(ConfigNode sourceNode, Recording rec)
        {
            bool useSectionAuthoritative = ShouldReadSectionAuthoritativeTrajectory(sourceNode);

            if (useSectionAuthoritative)
            {
                rec.TrackSections.Clear();
                DeserializeTrackSections(sourceNode, rec.TrackSections);

                int dedupedPointCopies = RebuildPointsFromTrackSections(rec.TrackSections, rec.Points);
                int dedupedOrbitCopies = RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, rec.OrbitSegments);

                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Verbose("RecordingStore",
                        $"DeserializeTrajectoryFrom: recording={rec.RecordingId} " +
                        $"using section-authoritative path sections={rec.TrackSections.Count} rebuiltPoints={rec.Points.Count} " +
                        $"dedupedPointCopies={dedupedPointCopies} rebuiltOrbitSegments={rec.OrbitSegments.Count} " +
                        $"dedupedOrbitCopies={dedupedOrbitCopies}");
                }
            }
            else
            {
                DeserializePoints(sourceNode, rec);
                DeserializeOrbitSegments(sourceNode, rec);
                DeserializeTrackSections(sourceNode, rec.TrackSections);
                // No checkpoint-section promotion on READ: SerializeTrajectoryInto runs the
                // write-path Ensure before it writes, so a current node is already normalized.

                bool healedMalformedFlatFallback = false;
                if (rec.TrackSections.Count > 0)
                {
                    // markDirty: false - same reading as the binary read path: a READ must
                    // not rewrite the file it just read, because the rewrite advances the
                    // SidecarEpoch every committed route captured as proof-of-source
                    // (todo ROUTE-SOURCECHANGED-AT-LOAD-AFTER-SIDECAR-EPOCH-DRIFT).
                    healedMalformedFlatFallback = TryHealMalformedFlatFallbackTrajectoryFromTrackSections(
                        rec, allowRelativeSections: true, markDirty: false);
                    if (healedMalformedFlatFallback && !RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Verbose("RecordingStore",
                            $"DeserializeTrajectoryFrom: recording={rec.RecordingId} " +
                            $"healed malformed flat fallback using track-section prefix " +
                            $"points={rec.Points.Count} orbitSegments={rec.OrbitSegments.Count} " +
                            $"trackSections={rec.TrackSections.Count}");
                    }
                }

                if (rec.TrackSections.Count > 0)
                {
                    if (!RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Verbose("RecordingStore",
                            $"DeserializeTrajectoryFrom: recording={rec.RecordingId} " +
                            $"used flat fallback path points={rec.Points.Count} orbitSegments={rec.OrbitSegments.Count} " +
                            $"trackSections={rec.TrackSections.Count}");
                    }
                }
            }

            // #419-class load-time invariant: drop any non-monotonic flat point so a
            // recording persisted before the foreground recorder's monotonicity guard
            // (a sub-1s stale-UT seam) loads clean. Mirrors the binary-load guard.
            DropBackwardPointsAfterRead(rec, "DeserializeTrajectoryFrom");

            DeserializePartEvents(sourceNode, rec);
            DeserializeFlagEvents(sourceNode, rec);
            DeserializeSegmentEvents(sourceNode, rec.SegmentEvents);
        }

        /// <summary>
        /// Deserializes POINT nodes from a trajectory ConfigNode into the recording's Points list.
        /// </summary>
        internal static void DeserializePoints(ConfigNode sourceNode, Recording rec)
        {
            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode[] ptNodes = sourceNode.GetNodes("POINT");
            int parseFailCount = 0;
            for (int i = 0; i < ptNodes.Length; i++)
            {
                var ptNode = ptNodes[i];
                bool utOk = double.TryParse(ptNode.GetValue("ut"), ns, ic, out _);
                if (!utOk)
                    parseFailCount++;

                rec.Points.Add(DeserializePoint(ptNode, ns, ic));
            }
            if (parseFailCount > 0)
                RecordingStore.Log($"[Parsek] WARNING: {parseFailCount}/{ptNodes.Length} trajectory points had unparseable UT in recording {rec.RecordingId}");
        }

        /// <summary>
        /// Deserializes ORBIT_SEGMENT nodes from a trajectory ConfigNode into the recording's OrbitSegments list.
        /// </summary>
        internal static void DeserializeOrbitSegments(ConfigNode sourceNode, Recording rec)
        {
            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode[] segNodes = sourceNode.GetNodes("ORBIT_SEGMENT");
            for (int s = 0; s < segNodes.Length; s++)
                rec.OrbitSegments.Add(DeserializeOrbitSegment(segNodes[s], ns, ic));

        }

        /// <summary>
        /// Deserializes PART_EVENT nodes from a trajectory ConfigNode into the recording's PartEvents list.
        /// </summary>
        internal static void DeserializePartEvents(ConfigNode sourceNode, Recording rec)
        {
            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode[] peNodes = sourceNode.GetNodes("PART_EVENT");
            for (int pe = 0; pe < peNodes.Length; pe++)
            {
                var peNode = peNodes[pe];
                var evt = new PartEvent();

                double.TryParse(peNode.GetValue("ut"), ns, ic, out evt.ut);
                uint pid;
                if (uint.TryParse(peNode.GetValue("pid"), NumberStyles.Integer, ic, out pid))
                    evt.partPersistentId = pid;
                int typeInt;
                if (int.TryParse(peNode.GetValue("type"), NumberStyles.Integer, ic, out typeInt))
                {
                    if (Enum.IsDefined(typeof(PartEventType), typeInt))
                        evt.eventType = (PartEventType)typeInt;
                    else
                    {
                        RecordingStore.Log($"[Recording] Skipping unknown PartEvent type={typeInt} in recording {rec.RecordingId}");
                        continue;
                    }
                }
                evt.partName = peNode.GetValue("part") ?? "";

                float val;
                if (float.TryParse(peNode.GetValue("value"), ns, ic, out val))
                    evt.value = val;
                int midx;
                if (int.TryParse(peNode.GetValue("midx"), NumberStyles.Integer, ic, out midx))
                    evt.moduleIndex = midx;

                rec.PartEvents.Add(evt);
            }
        }

        /// <summary>
        /// Deserializes FLAG_EVENT nodes from a trajectory ConfigNode into the recording's FlagEvents list.
        /// </summary>
        internal static void DeserializeFlagEvents(ConfigNode sourceNode, Recording rec)
        {
            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode[] feNodes = sourceNode.GetNodes("FLAG_EVENT");
            for (int fe = 0; fe < feNodes.Length; fe++)
            {
                var feNode = feNodes[fe];
                var evt = new FlagEvent();

                double.TryParse(feNode.GetValue("ut"), ns, ic, out evt.ut);
                evt.flagSiteName = feNode.GetValue("name") ?? "";
                evt.placedBy = feNode.GetValue("placedBy") ?? "";
                evt.plaqueText = feNode.GetValue("plaqueText") ?? "";
                evt.flagURL = feNode.GetValue("flagURL") ?? "";
                double.TryParse(feNode.GetValue("lat"), ns, ic, out evt.latitude);
                double.TryParse(feNode.GetValue("lon"), ns, ic, out evt.longitude);
                double.TryParse(feNode.GetValue("alt"), ns, ic, out evt.altitude);
                float.TryParse(feNode.GetValue("rotX"), ns, ic, out evt.rotX);
                float.TryParse(feNode.GetValue("rotY"), ns, ic, out evt.rotY);
                float.TryParse(feNode.GetValue("rotZ"), ns, ic, out evt.rotZ);
                float.TryParse(feNode.GetValue("rotW"), ns, ic, out evt.rotW);
                evt.bodyName = feNode.GetValue("body") ?? "Kerbin";

                rec.FlagEvents.Add(evt);
            }

        }

        /// <summary>
        /// Serializes SegmentEvent entries as SEGMENT_EVENT child nodes.
        /// </summary>
        internal static void SerializeSegmentEvents(ConfigNode parent, List<SegmentEvent> events)
        {
            if (events == null || events.Count == 0)
            {
                return;
            }

            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];
                ConfigNode evtNode = parent.AddNode("SEGMENT_EVENT");
                evtNode.AddValue("ut", evt.ut.ToString("R", ic));
                evtNode.AddValue("type", ((int)evt.type).ToString(ic));
                if (!string.IsNullOrEmpty(evt.details))
                    evtNode.AddValue("details", evt.details);
            }

        }

        /// <summary>
        /// Deserializes SEGMENT_EVENT child nodes into the given list.
        /// Unknown type values are skipped with a warning log.
        /// Missing ut values cause the event to be skipped.
        /// </summary>
        internal static void DeserializeSegmentEvents(ConfigNode parent, List<SegmentEvent> events)
        {
            ConfigNode[] seNodes = parent.GetNodes("SEGMENT_EVENT");
            if (seNodes.Length == 0)
                return;

            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;
            int skipped = 0;

            for (int i = 0; i < seNodes.Length; i++)
            {
                var seNode = seNodes[i];

                double ut;
                if (!double.TryParse(seNode.GetValue("ut"), ns, ic, out ut))
                {
                    RecordingStore.Log("[Recording] WARNING: Skipping SEGMENT_EVENT with missing or unparseable ut");
                    skipped++;
                    continue;
                }

                int typeInt;
                if (!int.TryParse(seNode.GetValue("type"), NumberStyles.Integer, ic, out typeInt))
                {
                    RecordingStore.Log("[Recording] WARNING: Skipping SEGMENT_EVENT with unparseable type");
                    skipped++;
                    continue;
                }
                if (!Enum.IsDefined(typeof(SegmentEventType), typeInt))
                {
                    RecordingStore.Log($"[Recording] WARNING: Skipping SEGMENT_EVENT with unknown type={typeInt}");
                    skipped++;
                    continue;
                }

                var evt = new SegmentEvent
                {
                    ut = ut,
                    type = (SegmentEventType)typeInt,
                    details = seNode.GetValue("details")
                };
                events.Add(evt);
            }

            if (skipped > 0)
                ParsekLog.Warn("RecordingStore", $"DeserializeSegmentEvents: {skipped}/{seNodes.Length} events skipped");
        }

        /// <summary>
        /// Serializes TrackSection list into TRACK_SECTION ConfigNodes under the given parent.
        /// Each section carries its own environment classification, reference frame, and nested
        /// trajectory data (POINT nodes for Absolute/Relative and densified OrbitalCheckpoint
        /// frames, ORBIT_SEGMENT nodes for OrbitalCheckpoint source elements).
        /// </summary>
        internal static void SerializeTrackSections(
            ConfigNode parent,
            List<TrackSection> tracks)
        {
            if (tracks == null || tracks.Count == 0)
            {
                return;
            }

            var ic = CultureInfo.InvariantCulture;

            // Batch-counting convention (todo entry 160: this loop was ~184 Verbose lines per session, one per
            // non-default-source section across every recording saved). The sources are collected here and emitted
            // as ONE summary line after the loop, which still names each index and its source.
            var nonDefaultSources = new List<string>();

            for (int t = 0; t < tracks.Count; t++)
            {
                var track = tracks[t];
                ConfigNode tsNode = parent.AddNode("TRACK_SECTION");

                tsNode.AddValue("env", ((int)track.environment).ToString(ic));
                tsNode.AddValue("ref", ((int)track.referenceFrame).ToString(ic));
                tsNode.AddValue("startUT", track.startUT.ToString("R", ic));
                tsNode.AddValue("endUT", track.endUT.ToString("R", ic));
                tsNode.AddValue("sampleRate", track.sampleRateHz.ToString("R", ic));

                // Source: sparse — only write when not Active (default)
                if (track.source != TrackSectionSource.Active)
                {
                    tsNode.AddValue("src", ((int)track.source).ToString(ic));
                    nonDefaultSources.Add($"[{t.ToString(ic)}] source={track.source}");
                }

                // Boundary discontinuity: sparse — only write when > 0
                if (track.boundaryDiscontinuityMeters > 0f)
                    tsNode.AddValue("bdisc", track.boundaryDiscontinuityMeters.ToString("R", ic));

                // Altitude range: sparse — only write when tracked (non-NaN)
                if (!float.IsNaN(track.minAltitude))
                    tsNode.AddValue("minAlt", track.minAltitude.ToString("R", ic));
                if (!float.IsNaN(track.maxAltitude))
                    tsNode.AddValue("maxAlt", track.maxAltitude.ToString("R", ic));

                if (!string.IsNullOrEmpty(track.anchorRecordingId))
                    tsNode.AddValue("anchorRecordingId", track.anchorRecordingId);

                // Loop-relative live anchor pid (TrackSection.anchorVesselId); the text and binary
                // codecs keep round-trip parity for it.
                if (track.anchorVesselId != 0)
                    tsNode.AddValue("anchorPid", track.anchorVesselId.ToString(ic));

                // Producer-C boundary seam flag: sparse — only write when set. Forward-tolerant
                // for legacy text loaders (unknown key is silently ignored). See
                // docs/dev/plans/optimizer-persistence-split.md §5.3.
                if (track.isBoundarySeam)
                    tsNode.AddValue("seam", "1");

                // Nested trajectory data depends on reference frame
                if (track.referenceFrame == ReferenceFrame.Absolute ||
                    track.referenceFrame == ReferenceFrame.Relative)
                {
                    var frames = track.frames;
                    if (frames != null)
                    {
                        for (int i = 0; i < frames.Count; i++)
                            SerializePoint(tsNode, frames[i], ic);
                    }

                    if (track.referenceFrame == ReferenceFrame.Relative)
                    {
                        var bodyFixedFrames = track.bodyFixedFrames;
                        if (bodyFixedFrames != null)
                        {
                            for (int i = 0; i < bodyFixedFrames.Count; i++)
                            {
                                ConfigNode ptNode = tsNode.AddNode("BODY_FIXED_POINT");
                                SerializePointValues(ptNode, bodyFixedFrames[i], ic);
                            }
                        }
                    }
                }
                else if (track.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    var frames = track.frames;
                    if (frames != null)
                    {
                        for (int i = 0; i < frames.Count; i++)
                            SerializePoint(tsNode, frames[i], ic);
                    }

                    var checkpoints = track.checkpoints;
                    if (checkpoints != null)
                    {
                        for (int s = 0; s < checkpoints.Count; s++)
                            SerializeOrbitSegment(tsNode, checkpoints[s], ic);
                    }
                }

            }

            if (nonDefaultSources.Count > 0)
                ParsekLog.Verbose("RecordingStore",
                    $"SerializeTrackSections: wrote {tracks.Count.ToString(ic)} sections, " +
                    $"{nonDefaultSources.Count.ToString(ic)} with a non-default source: " +
                    string.Join(", ", nonDefaultSources.ToArray()));
        }

        /// <summary>
        /// Deserializes TRACK_SECTION ConfigNodes from the given parent into the tracks list.
        /// Unknown environment or reference frame values cause the entire section to be skipped
        /// with a warning (forward tolerance for future enum additions).
        /// </summary>
        internal static void DeserializeTrackSections(ConfigNode parent, List<TrackSection> tracks)
        {
            var ns = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode[] tsNodes = parent.GetNodes("TRACK_SECTION");
            if (tsNodes.Length == 0)
            {
                return;
            }

            for (int t = 0; t < tsNodes.Length; t++)
            {
                var tsNode = tsNodes[t];
                var section = new TrackSection();

                // Parse environment enum (skip section if unknown)
                int envInt;
                if (!int.TryParse(tsNode.GetValue("env"), NumberStyles.Integer, ic, out envInt))
                {
                    ParsekLog.Warn("RecordingStore",
                        $"DeserializeTrackSections: section [{t}] has unparseable env — skipping");
                    continue;
                }
                if (!Enum.IsDefined(typeof(SegmentEnvironment), envInt))
                {
                    ParsekLog.Warn("RecordingStore",
                        $"DeserializeTrackSections: section [{t}] has unknown env={envInt} — skipping");
                    continue;
                }
                section.environment = (SegmentEnvironment)envInt;

                // Parse reference frame enum (skip section if unknown)
                int refInt;
                if (!int.TryParse(tsNode.GetValue("ref"), NumberStyles.Integer, ic, out refInt))
                {
                    ParsekLog.Warn("RecordingStore",
                        $"DeserializeTrackSections: section [{t}] has unparseable ref — skipping");
                    continue;
                }
                if (!Enum.IsDefined(typeof(ReferenceFrame), refInt))
                {
                    ParsekLog.Warn("RecordingStore",
                        $"DeserializeTrackSections: section [{t}] has unknown ref={refInt} — skipping");
                    continue;
                }
                section.referenceFrame = (ReferenceFrame)refInt;

                // Parse scalar fields
                double.TryParse(tsNode.GetValue("startUT"), ns, ic, out section.startUT);
                double.TryParse(tsNode.GetValue("endUT"), ns, ic, out section.endUT);
                float.TryParse(tsNode.GetValue("sampleRate"), ns, ic, out section.sampleRateHz);

                // Source: defaults to Active (0) when absent — backward compatible
                string srcStr = tsNode.GetValue("src");
                if (srcStr != null)
                {
                    int srcInt;
                    if (int.TryParse(srcStr, NumberStyles.Integer, ic, out srcInt))
                    {
                        if (Enum.IsDefined(typeof(TrackSectionSource), srcInt))
                        {
                            section.source = (TrackSectionSource)srcInt;
                            ParsekLog.Verbose("RecordingStore",
                                $"DeserializeTrackSections: [{t}] loaded source={section.source}");
                        }
                        else
                        {
                            ParsekLog.Warn("RecordingStore",
                                $"DeserializeTrackSections: [{t}] unknown TrackSectionSource value={srcInt}, defaulting to Active");
                        }
                    }
                }
                // else: absent key — defaults to Active (struct default = 0)

                // Boundary discontinuity: defaults to 0 when absent — backward compatible
                float bdisc;
                if (float.TryParse(tsNode.GetValue("bdisc"), ns, ic, out bdisc))
                    section.boundaryDiscontinuityMeters = bdisc;

                // Altitude range: defaults to NaN when absent (legacy recordings)
                float minAlt, maxAlt;
                section.minAltitude = float.TryParse(tsNode.GetValue("minAlt"), ns, ic, out minAlt)
                    ? minAlt : float.NaN;
                section.maxAltitude = float.TryParse(tsNode.GetValue("maxAlt"), ns, ic, out maxAlt)
                    ? maxAlt : float.NaN;

                uint anchorPid;
                if (uint.TryParse(tsNode.GetValue("anchorPid"), NumberStyles.Integer, ic, out anchorPid))
                    section.anchorVesselId = anchorPid;
                section.anchorRecordingId = tsNode.GetValue("anchorRecordingId");

                // Producer-C boundary seam flag: defaults to false when absent — forward-tolerant
                // for legacy text recordings that were written before v8.
                string seamStr = tsNode.GetValue("seam");
                if (seamStr == "1")
                    section.isBoundarySeam = true;

                // Parse nested trajectory data based on reference frame
                if (section.referenceFrame == ReferenceFrame.Absolute ||
                    section.referenceFrame == ReferenceFrame.Relative)
                {
                    section.frames = new List<TrajectoryPoint>();
                    ConfigNode[] ptNodes = tsNode.GetNodes("POINT");
                    for (int i = 0; i < ptNodes.Length; i++)
                        section.frames.Add(DeserializePoint(ptNodes[i], ns, ic));

                    if (section.referenceFrame == ReferenceFrame.Relative)
                    {
                        section.bodyFixedFrames = new List<TrajectoryPoint>();
                        ConfigNode[] absPtNodes = tsNode.GetNodes("BODY_FIXED_POINT");
                        for (int i = 0; i < absPtNodes.Length; i++)
                            section.bodyFixedFrames.Add(DeserializePoint(absPtNodes[i], ns, ic));
                    }
                }
                else if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    section.frames = new List<TrajectoryPoint>();
                    ConfigNode[] ptNodes = tsNode.GetNodes("POINT");
                    for (int i = 0; i < ptNodes.Length; i++)
                        section.frames.Add(DeserializePoint(ptNodes[i], ns, ic));

                    section.checkpoints = new List<OrbitSegment>();
                    ConfigNode[] segNodes = tsNode.GetNodes("ORBIT_SEGMENT");
                    for (int s = 0; s < segNodes.Length; s++)
                        section.checkpoints.Add(DeserializeOrbitSegment(segNodes[s], ns, ic));
                }

                // Initialize null lists to empty for frames that don't have nested data
                if (section.frames == null)
                    section.frames = new List<TrajectoryPoint>();
                if (section.checkpoints == null)
                    section.checkpoints = new List<OrbitSegment>();
                if (section.referenceFrame == ReferenceFrame.Relative && section.bodyFixedFrames == null)
                    section.bodyFixedFrames = new List<TrajectoryPoint>();

                tracks.Add(section);
            }
        }

        #endregion
    }
}
