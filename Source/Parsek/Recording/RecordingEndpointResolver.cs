using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static class RecordingEndpointResolver
    {
        private const double EndpointEpsilon = 1e-6;

        /// <summary>
        /// Index of the orbit segment that ends last: the largest endUT, the later index on a
        /// tie. The flat list is sorted by startUT, so a rails span the recorder closed twice
        /// (two segments with one startUT, todo ORBIT-SEGMENT-DUPLICATE-RAILS-SPAN) can put the
        /// shorter copy at [Count-1]. -1 for a null or empty list. Pure.
        /// </summary>
        internal static int LastEndingOrbitSegmentIndex(IList<OrbitSegment> segments)
        {
            if (segments == null || segments.Count == 0)
                return -1;
            int best = segments.Count - 1;
            for (int i = segments.Count - 2; i >= 0; i--)
            {
                if (segments[i].endUT > segments[best].endUT)
                    best = i;
            }
            return best;
        }

        /// <summary>The segment <see cref="LastEndingOrbitSegmentIndex"/> names. Pure.</summary>
        internal static bool TryGetLastEndingOrbitSegment(
            IList<OrbitSegment> segments, out OrbitSegment segment)
        {
            int index = LastEndingOrbitSegmentIndex(segments);
            segment = index >= 0 ? segments[index] : default(OrbitSegment);
            return index >= 0;
        }

        internal const string EndpointSeedSourceSegment = "endpoint-segment";
        internal const string EndpointSeedSourceTerminalOrbit = "endpoint-terminal-orbit";

        /// <summary>
        /// The endpoint seed source the map's endpoint-tail check reads. A terminal-orbit seed of
        /// a recording whose points continue past its last orbit segment is the family the
        /// stale endpoint segment was before todo FLIGHT-END-SEGMENT-BEFORE-POINTS (the tail
        /// may describe the end better than an older orbit), so it reads as
        /// <see cref="EndpointSeedSourceSegment"/>; every other source passes through. Pure.
        /// </summary>
        internal static string EndpointTailFamilySource(string endpointSeedSource, bool pointsPastLastSegment)
        {
            return pointsPastLastSegment
                && string.Equals(endpointSeedSource, EndpointSeedSourceTerminalOrbit, StringComparison.Ordinal)
                ? EndpointSeedSourceSegment
                : endpointSeedSource;
        }

        /// <summary>
        /// True when authored trajectory points continue past the end of the last orbit segment
        /// (todo FLIGHT-END-SEGMENT-BEFORE-POINTS): the recording does not end on that segment,
        /// so its endpoint is the later points (a capture burn flown after the last coast, or a
        /// coast sampled after the last time warp), never the segment end. A point at the
        /// segment end (within epsilon) still ends on the segment. Pure.
        /// </summary>
        internal static bool PointsContinuePastLastOrbitSegment(IPlaybackTrajectory traj)
        {
            if (traj?.Points == null || traj.Points.Count == 0)
                return false;
            if (!TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment))
                return false;
            return lastSegment.endUT < traj.Points[traj.Points.Count - 1].ut - EndpointEpsilon;
        }

        /// <summary>
        /// <see cref="PointsContinuePastLastOrbitSegment"/> for a last segment on
        /// <paramref name="bodyName"/>: the shape the terminal-orbit-aligned decision named an
        /// orbit endpoint before todo FLIGHT-END-SEGMENT-BEFORE-POINTS (it required the last
        /// segment on the terminal orbit's body). A last segment on another body (a transfer
        /// coast before the points in the next SOI) never was. Pure.
        /// </summary>
        internal static bool PointsContinuePastLastOrbitSegmentOnBody(IPlaybackTrajectory traj, string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName) || !PointsContinuePastLastOrbitSegment(traj))
                return false;
            TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment);
            return string.Equals(lastSegment.bodyName, bodyName, StringComparison.Ordinal);
        }

        internal struct EndpointOrbitSeedDiagnostics
        {
            public string Source;
            public string EndpointBodyName;
            public string FailureReason;
        }

        internal static bool TryGetPreferredEndpointBodyName(Recording rec, out string bodyName)
        {
            bodyName = null;
            if (rec == null)
                return false;

            if (TryGetPersistedEndpointDecision(rec, out _, out bodyName))
                return true;
            return TryComputeEndpointDecisionFromData(rec, out _, out bodyName);
        }

        internal static string GetPreferredEndpointBodyName(Recording rec)
            => TryGetPreferredEndpointBodyName(rec, out string bodyName) ? bodyName : "Kerbin";

        internal static bool TryGetExplicitEndpointBodyName(Recording rec, out string bodyName)
        {
            bodyName = null;
            if (rec == null)
                return false;

            RecordingEndpointPhase phase;
            if (TryGetPersistedEndpointDecision(rec, out phase, out bodyName)
                || TryComputeEndpointDecisionFromData(rec, out phase, out bodyName))
            {
                return phase != RecordingEndpointPhase.OrbitSegment
                    && !string.IsNullOrEmpty(bodyName);
            }

            bodyName = null;
            return false;
        }

        internal static bool TryGetPreferredEndpointBodyName(IPlaybackTrajectory traj, out string bodyName)
        {
            bodyName = null;
            if (traj == null)
                return false;

            if (TryGetPersistedEndpointDecision(traj, out _, out bodyName))
                return true;

            if (TryGetTerminalOrbitAlignedOrbitDecision(traj, out bodyName))
                return true;

            if (ShouldUseOrbitEndpointByHeuristic(traj)
                && traj.OrbitSegments != null
                && traj.OrbitSegments.Count > 0)
            {
                TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment);
                if (!string.IsNullOrEmpty(lastSegment.bodyName))
                {
                    bodyName = lastSegment.bodyName;
                    return true;
                }
            }

            if (traj.Points != null && traj.Points.Count > 0)
            {
                string pointBody = traj.Points[traj.Points.Count - 1].bodyName;
                if (!string.IsNullOrEmpty(pointBody))
                {
                    bodyName = pointBody;
                    return true;
                }
            }

            if (traj.SurfacePos.HasValue && !string.IsNullOrEmpty(traj.SurfacePos.Value.body))
            {
                bodyName = traj.SurfacePos.Value.body;
                return true;
            }

            return false;
        }
        internal static bool RefreshEndpointDecision(
            Recording rec,
            string context = null,
            bool logDecision = true)
        {
            if (rec == null)
                return false;

            RecordingEndpointPhase phaseBefore = rec.EndpointPhase;
            string bodyBefore = rec.EndpointBodyName;

            if (!TryComputeEndpointDecisionFromData(rec, out RecordingEndpointPhase phase, out string bodyName))
            {
                bool hadPersistedDecision = rec.EndpointPhase != RecordingEndpointPhase.Unknown
                    || !string.IsNullOrEmpty(rec.EndpointBodyName);
                rec.EndpointPhase = RecordingEndpointPhase.Unknown;
                rec.EndpointBodyName = null;
                if (logDecision)
                {
                    LogEndpointDecision(
                        "RefreshEndpointDecision",
                        context,
                        rec,
                        phaseBefore,
                        bodyBefore,
                        rec.EndpointPhase,
                        rec.EndpointBodyName,
                        hadPersistedDecision,
                        resolved: false);
                }
                return hadPersistedDecision;
            }

            bool changed = rec.EndpointPhase != phase
                || !string.Equals(rec.EndpointBodyName, bodyName, StringComparison.Ordinal);
            rec.EndpointPhase = phase;
            rec.EndpointBodyName = bodyName;
            if (logDecision)
            {
                LogEndpointDecision(
                    "RefreshEndpointDecision",
                    context,
                    rec,
                    phaseBefore,
                    bodyBefore,
                    rec.EndpointPhase,
                    rec.EndpointBodyName,
                    changed,
                    resolved: true);
            }
            return changed;
        }

        internal static bool BackfillEndpointDecision(Recording rec, string context = null)
        {
            if (rec == null)
                return false;

            RecordingEndpointPhase phaseBefore = rec.EndpointPhase;
            string bodyBefore = rec.EndpointBodyName;
            if (TryGetPersistedEndpointDecision(rec, out _, out _))
            {
                LogEndpointDecision(
                    "BackfillEndpointDecision",
                    context,
                    rec,
                    phaseBefore,
                    bodyBefore,
                    rec.EndpointPhase,
                    rec.EndpointBodyName,
                    changed: false,
                    resolved: true,
                    skippedPersisted: true);
                return false;
            }

            bool changed = RefreshEndpointDecision(rec, context, logDecision: false);
            LogEndpointDecision(
                "BackfillEndpointDecision",
                context,
                rec,
                phaseBefore,
                bodyBefore,
                rec.EndpointPhase,
                rec.EndpointBodyName,
                changed,
                resolved: rec.EndpointPhase != RecordingEndpointPhase.Unknown
                    || !string.IsNullOrEmpty(rec.EndpointBodyName));
            return changed;
        }

        internal static bool ShouldUseOrbitEndpoint(IPlaybackTrajectory traj)
        {
            if (traj?.OrbitSegments == null || traj.OrbitSegments.Count == 0)
                return false;

            if (TryGetPersistedEndpointDecision(traj, out RecordingEndpointPhase phase, out _))
            {
                if (phase != RecordingEndpointPhase.OrbitSegment)
                    return false;
                // A decision persisted before todo FLIGHT-END-SEGMENT-BEFORE-POINTS may name the
                // last orbit segment although authored points continue past it; the points end
                // the recording, so the persisted orbit endpoint is not honoured.
                if (PointsContinuePastLastOrbitSegment(traj))
                {
                    ParsekLog.VerboseRateLimited("EndpointDecision",
                        "persisted-orbit-endpoint-before-points-" + (traj.RecordingId ?? "(null)"),
                        () => "ShouldUseOrbitEndpoint: persisted OrbitSegment endpoint ignored for "
                            + (traj.RecordingId ?? "(null)")
                            + ": authored points continue past the last orbit segment "
                            + FormatSegmentVersusPoint(traj),
                        30.0);
                    return false;
                }
                return true;
            }

            if (TryGetTerminalOrbitAlignedOrbitDecision(traj, out _))
                return true;

            return ShouldUseOrbitEndpointByHeuristic(traj);
        }

        internal static bool TryGetOrbitEndpointUT(IPlaybackTrajectory traj, out double ut)
        {
            ut = 0.0;
            if (traj?.OrbitSegments == null || traj.OrbitSegments.Count == 0)
                return false;

            if (!ShouldUseOrbitEndpoint(traj))
                return false;

            TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment);
            ut = lastSegment.endUT;
            return true;
        }

        internal static bool TryGetEndpointAlignedOrbitSeed(
            IPlaybackTrajectory traj,
            out double inclination,
            out double eccentricity,
            out double semiMajorAxis,
            out double lan,
            out double argumentOfPeriapsis,
            out double meanAnomalyAtEpoch,
            out double epoch,
            out string bodyName,
            IReadOnlyList<OrbitSegment> chainTipSegments = null)
        {
            return TryGetEndpointAlignedOrbitSeed(
                traj,
                out inclination,
                out eccentricity,
                out semiMajorAxis,
                out lan,
                out argumentOfPeriapsis,
                out meanAnomalyAtEpoch,
                out epoch,
                out bodyName,
                out _,
                chainTipSegments);
        }

        internal static bool TryGetEndpointAlignedOrbitSeed(
            IPlaybackTrajectory traj,
            out double inclination,
            out double eccentricity,
            out double semiMajorAxis,
            out double lan,
            out double argumentOfPeriapsis,
            out double meanAnomalyAtEpoch,
            out double epoch,
            out string bodyName,
            out EndpointOrbitSeedDiagnostics diagnostics,
            IReadOnlyList<OrbitSegment> chainTipSegments = null)
        {
            inclination = 0.0;
            eccentricity = 0.0;
            semiMajorAxis = 0.0;
            lan = 0.0;
            argumentOfPeriapsis = 0.0;
            meanAnomalyAtEpoch = 0.0;
            epoch = 0.0;
            bodyName = null;
            diagnostics = new EndpointOrbitSeedDiagnostics
            {
                Source = "none",
                EndpointBodyName = null,
                FailureReason = null
            };

            if (traj == null)
            {
                diagnostics.FailureReason = "null-trajectory";
                return false;
            }

            if (!TryGetPreferredEndpointBodyName(traj, out string endpointBody))
            {
                diagnostics.FailureReason = "no-endpoint-body";
                return false;
            }

            diagnostics.EndpointBodyName = endpointBody;

            bool endpointUsesOrbitSegment = ShouldUseOrbitEndpoint(traj);
            bool terminalBodyConflicts = HasRecordedTerminalOrbit(traj)
                && !string.IsNullOrEmpty(endpointBody)
                && !string.Equals(traj.TerminalOrbitBody, endpointBody, StringComparison.Ordinal);

            bool TryGetLastMatchingSegment(out double segInclination,
                out double segEccentricity,
                out double segSemiMajorAxis,
                out double segLan,
                out double segArgumentOfPeriapsis,
                out double segMeanAnomalyAtEpoch,
                out double segEpoch,
                out string segBodyName)
            {
                segInclination = 0.0;
                segEccentricity = 0.0;
                segSemiMajorAxis = 0.0;
                segLan = 0.0;
                segArgumentOfPeriapsis = 0.0;
                segMeanAnomalyAtEpoch = 0.0;
                segEpoch = 0.0;
                segBodyName = null;

                // PREDICTED-TAIL defect B: on a chain HEAD every conic (including the
                // scene-exit predicted tail) lives on the TIP, so the recording's OWN list is
                // empty and the endpoint seed fell through to the state vector. Fall back to the
                // caller-supplied EFFECTIVE-TIP list; null / empty keeps the pre-2026-09-08
                // behaviour exactly, and a recording with its own segments never consults it.
                IReadOnlyList<OrbitSegment> walkSegments =
                    traj.OrbitSegments != null && traj.OrbitSegments.Count > 0
                        ? (IReadOnlyList<OrbitSegment>)traj.OrbitSegments
                        : chainTipSegments;
                if (walkSegments == null)
                    return false;

                for (int i = walkSegments.Count - 1; i >= 0; i--)
                {
                    OrbitSegment seg = walkSegments[i];
                    if (!string.Equals(seg.bodyName, endpointBody, StringComparison.Ordinal)
                        || seg.semiMajorAxis <= 0.0)
                    {
                        continue;
                    }

                    segInclination = seg.inclination;
                    segEccentricity = seg.eccentricity;
                    segSemiMajorAxis = seg.semiMajorAxis;
                    segLan = seg.longitudeOfAscendingNode;
                    segArgumentOfPeriapsis = seg.argumentOfPeriapsis;
                    segMeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch;
                    segEpoch = seg.epoch;
                    segBodyName = seg.bodyName;
                    return true;
                }

                return false;
            }

            bool hasMatchingTerminalOrbit = CanUseTerminalOrbitSeedForEndpoint(traj, endpointBody);

            if (endpointUsesOrbitSegment)
            {
                if (TryGetLastMatchingSegment(
                    out inclination,
                    out eccentricity,
                    out semiMajorAxis,
                    out lan,
                    out argumentOfPeriapsis,
                    out meanAnomalyAtEpoch,
                    out epoch,
                    out bodyName))
                {
                    diagnostics.Source = "endpoint-segment";
                    return true;
                }

                if (!hasMatchingTerminalOrbit)
                {
                    diagnostics.FailureReason = terminalBodyConflicts
                        ? "endpoint-conflict"
                        : "endpoint-orbit-segment-missing";
                    return false;
                }
            }

            if (hasMatchingTerminalOrbit)
            {
                inclination = traj.TerminalOrbitInclination;
                eccentricity = traj.TerminalOrbitEccentricity;
                semiMajorAxis = traj.TerminalOrbitSemiMajorAxis;
                lan = traj.TerminalOrbitLAN;
                argumentOfPeriapsis = traj.TerminalOrbitArgumentOfPeriapsis;
                meanAnomalyAtEpoch = traj.TerminalOrbitMeanAnomalyAtEpoch;
                epoch = traj.TerminalOrbitEpoch;
                bodyName = traj.TerminalOrbitBody;
                diagnostics.Source = "endpoint-terminal-orbit";
                return true;
            }

            if (TryGetLastMatchingSegment(
                out inclination,
                out eccentricity,
                out semiMajorAxis,
                out lan,
                out argumentOfPeriapsis,
                out meanAnomalyAtEpoch,
                out epoch,
                out bodyName))
            {
                diagnostics.Source = "endpoint-segment";
                return true;
            }

            diagnostics.FailureReason = terminalBodyConflicts
                ? "endpoint-conflict"
                : "no-matching-orbit-seed";
            return false;
        }

        private static bool CanUseTerminalOrbitSeedForEndpoint(
            IPlaybackTrajectory traj,
            string endpointBody)
        {
            if (!HasRecordedTerminalOrbit(traj)
                || string.IsNullOrEmpty(endpointBody)
                || !string.Equals(traj.TerminalOrbitBody, endpointBody, StringComparison.Ordinal))
            {
                return false;
            }

            if (!traj.TerminalStateValue.HasValue)
                return true;

            switch (traj.TerminalStateValue.Value)
            {
                case TerminalState.Orbiting:
                case TerminalState.SubOrbital:
                case TerminalState.Docked:
                    return true;
                default:
                    return false;
            }
        }

        internal static bool TryGetOrbitEndpointCoordinates(
            IPlaybackTrajectory traj,
            out string bodyName,
            out double latitude,
            out double longitude,
            out double altitude)
        {
            bodyName = null;
            latitude = 0.0;
            longitude = 0.0;
            altitude = 0.0;

            if (!TryGetOrbitEndpointUT(traj, out double endpointUT))
                return false;

            TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment segment);
            string persistedBody = null;
            if (TryGetPersistedEndpointDecision(traj, out RecordingEndpointPhase phase, out persistedBody)
                && phase == RecordingEndpointPhase.OrbitSegment
                && !string.IsNullOrEmpty(segment.bodyName)
                && !string.Equals(segment.bodyName, persistedBody, StringComparison.Ordinal))
            {
                return false;
            }

            bodyName = !string.IsNullOrEmpty(segment.bodyName)
                ? segment.bodyName
                : persistedBody;
            if (string.IsNullOrEmpty(bodyName))
                return false;

            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
                return false;

            (latitude, longitude, altitude) = GhostExtender.PropagateOrbital(
                segment.inclination,
                segment.eccentricity,
                segment.semiMajorAxis,
                segment.longitudeOfAscendingNode,
                segment.argumentOfPeriapsis,
                segment.meanAnomalyAtEpoch,
                segment.epoch,
                body.Radius,
                body.gravParameter,
                endpointUT);
            return true;
        }

        internal static bool TryGetRecordingEndpointCoordinates(
            Recording rec,
            out string bodyName,
            out double latitude,
            out double longitude,
            out double altitude)
        {
            bodyName = null;
            latitude = 0.0;
            longitude = 0.0;
            altitude = 0.0;

            if (rec == null)
                return false;

            RecordingEndpointPhase phase;
            string resolvedBodyName;
            if (TryGetPersistedEndpointDecision(rec, out phase, out resolvedBodyName)
                && TryGetCoordinatesForPhase(
                    rec,
                    phase,
                    resolvedBodyName,
                    out bodyName,
                    out latitude,
                    out longitude,
                    out altitude))
            {
                return true;
            }

            return TryComputeEndpointDecisionFromData(rec, out phase, out resolvedBodyName)
                && TryGetCoordinatesForPhase(
                    rec,
                    phase,
                    resolvedBodyName,
                    out bodyName,
                    out latitude,
                    out longitude,
                    out altitude);
        }

        internal static bool TryGetPersistedEndpointDecision(
            IPlaybackTrajectory traj,
            out RecordingEndpointPhase phase,
            out string bodyName)
        {
            phase = RecordingEndpointPhase.Unknown;
            bodyName = null;

            if (traj == null)
                return false;

            if (traj.EndpointPhase == RecordingEndpointPhase.Unknown
                || string.IsNullOrEmpty(traj.EndpointBodyName))
            {
                return false;
            }

            phase = traj.EndpointPhase;
            bodyName = traj.EndpointBodyName;
            return true;
        }

        private static bool TryComputeEndpointDecisionFromData(
            Recording rec,
            out RecordingEndpointPhase phase,
            out string bodyName)
        {
            phase = RecordingEndpointPhase.Unknown;
            bodyName = null;

            if (rec == null)
                return false;

            if (rec.TerminalPosition.HasValue && !string.IsNullOrEmpty(rec.TerminalPosition.Value.body))
            {
                phase = RecordingEndpointPhase.TerminalPosition;
                bodyName = rec.TerminalPosition.Value.body;
                return true;
            }

            if (TryGetTerminalOrbitAlignedOrbitDecision(rec, out bodyName))
            {
                phase = RecordingEndpointPhase.OrbitSegment;
                return true;
            }

            if (ShouldUseOrbitEndpointByHeuristic(rec))
            {
                TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment lastOrbitSegment);
                string orbitBody = lastOrbitSegment.bodyName;
                if (!string.IsNullOrEmpty(orbitBody))
                {
                    phase = RecordingEndpointPhase.OrbitSegment;
                    bodyName = orbitBody;
                    return true;
                }
            }

            if (rec.Points != null && rec.Points.Count > 0)
            {
                string pointBody = rec.Points[rec.Points.Count - 1].bodyName;
                if (!string.IsNullOrEmpty(pointBody))
                {
                    phase = RecordingEndpointPhase.TrajectoryPoint;
                    bodyName = pointBody;
                    return true;
                }
            }

            if (rec.SurfacePos.HasValue && !string.IsNullOrEmpty(rec.SurfacePos.Value.body))
            {
                phase = RecordingEndpointPhase.SurfacePosition;
                bodyName = rec.SurfacePos.Value.body;
                return true;
            }

            return false;
        }

        private static bool TryGetCoordinatesForPhase(
            Recording rec,
            RecordingEndpointPhase phase,
            string resolvedBodyName,
            out string bodyName,
            out double latitude,
            out double longitude,
            out double altitude)
        {
            bodyName = null;
            latitude = 0.0;
            longitude = 0.0;
            altitude = 0.0;

            switch (phase)
            {
                case RecordingEndpointPhase.TerminalPosition:
                    if (rec.TerminalPosition.HasValue)
                    {
                        var terminal = rec.TerminalPosition.Value;
                        bodyName = !string.IsNullOrEmpty(terminal.body)
                            ? terminal.body
                            : resolvedBodyName;
                        if (string.IsNullOrEmpty(bodyName))
                            return false;
                        latitude = terminal.latitude;
                        longitude = terminal.longitude;
                        altitude = terminal.altitude;
                        return true;
                    }
                    break;

                case RecordingEndpointPhase.OrbitSegment:
                    if (TryGetOrbitEndpointCoordinates(rec, out bodyName, out latitude, out longitude, out altitude))
                        return true;
                    break;

                case RecordingEndpointPhase.TrajectoryPoint:
                    if (rec.Points != null && rec.Points.Count > 0)
                    {
                        var lastPoint = rec.Points[rec.Points.Count - 1];
                        // Inside a Relative section the flat point holds anchor-local metres in
                        // its lat / lon / alt fields; read the section's body-fixed shadow
                        // instead, or refuse (placing from metres puts the vessel deep inside
                        // the planet).
                        FlatPointFrame frame = FlatPointFrameDispatch.Classify(
                            rec.TrackSections, lastPoint, out TrajectoryPoint bodyFixedPoint);
                        if (frame == FlatPointFrame.RelativeNoShadow)
                        {
                            ParsekLog.Verbose("EndpointDecision",
                                $"TryGetCoordinatesForPhase: refused last point of '{rec.RecordingId ?? "(null)"}' " +
                                $"ut={lastPoint.ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                                "(Relative-frame offset with no body-fixed shadow)");
                            return false;
                        }
                        if (frame == FlatPointFrame.RelativeWithShadow)
                        {
                            ParsekLog.Verbose("EndpointDecision",
                                $"TryGetCoordinatesForPhase: last point of '{rec.RecordingId ?? "(null)"}' is a " +
                                "Relative-frame offset; using its body-fixed shadow");
                            lastPoint = bodyFixedPoint;
                        }
                        bodyName = !string.IsNullOrEmpty(lastPoint.bodyName)
                            ? lastPoint.bodyName
                            : resolvedBodyName;
                        if (string.IsNullOrEmpty(bodyName))
                            return false;
                        latitude = lastPoint.latitude;
                        longitude = lastPoint.longitude;
                        altitude = lastPoint.altitude;
                        return true;
                    }
                    break;

                case RecordingEndpointPhase.SurfacePosition:
                    if (rec.SurfacePos.HasValue)
                    {
                        var surface = rec.SurfacePos.Value;
                        bodyName = !string.IsNullOrEmpty(surface.body)
                            ? surface.body
                            : resolvedBodyName;
                        if (string.IsNullOrEmpty(bodyName))
                            return false;
                        latitude = surface.latitude;
                        longitude = surface.longitude;
                        altitude = surface.altitude;
                        return true;
                    }
                    break;
            }

            return false;
        }

        private static bool ShouldUseOrbitEndpointByHeuristic(IPlaybackTrajectory traj)
        {
            if (traj?.OrbitSegments == null || traj.OrbitSegments.Count == 0)
                return false;

            if (traj.Points == null || traj.Points.Count == 0)
                return true;

            double pointEndUT = traj.Points[traj.Points.Count - 1].ut;
            TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment);
            return lastSegment.endUT > pointEndUT + EndpointEpsilon;
        }

        private static bool TryGetTerminalOrbitAlignedOrbitDecision(
            IPlaybackTrajectory traj,
            out string bodyName)
        {
            bodyName = null;
            if (traj?.OrbitSegments == null || traj.OrbitSegments.Count == 0)
                return false;

            if (!HasRecordedTerminalOrbit(traj))
                return false;

            if (traj.TerminalStateValue.HasValue)
            {
                TerminalState terminalState = traj.TerminalStateValue.Value;
                if (terminalState != TerminalState.Orbiting
                    && terminalState != TerminalState.SubOrbital
                    && terminalState != TerminalState.Docked)
                {
                    return false;
                }
            }

            TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment lastSegment);
            if (string.IsNullOrEmpty(lastSegment.bodyName)
                || !string.Equals(lastSegment.bodyName, traj.TerminalOrbitBody, StringComparison.Ordinal))
            {
                return false;
            }

            if (traj.Points != null && traj.Points.Count > 0)
            {
                TrajectoryPoint lastPoint = traj.Points[traj.Points.Count - 1];
                if (!string.IsNullOrEmpty(lastPoint.bodyName)
                    && !string.Equals(lastPoint.bodyName, traj.TerminalOrbitBody, StringComparison.Ordinal)
                    && lastSegment.endUT <= lastPoint.ut + EndpointEpsilon)
                {
                    ParsekLog.Verbose("EndpointDecision",
                        "TryGetTerminalOrbitAlignedOrbitDecision: rejected terminal-orbit match " +
                        $"terminalBody={traj.TerminalOrbitBody} pointBody={lastPoint.bodyName} " +
                        $"segmentEndUT={lastSegment.endUT:F3} pointUT={lastPoint.ut:F3}");
                    return false;
                }

                // Same body, but the recording goes on past the last segment (a capture burn or
                // a coast sampled after the last time warp): the recording ends on its points,
                // whose end the terminal orbit describes, not on the earlier segment
                // (todo FLIGHT-END-SEGMENT-BEFORE-POINTS).
                if (lastSegment.endUT < lastPoint.ut - EndpointEpsilon)
                {
                    // Rate-limited per recording: the map and the endpoint readers ask this every
                    // frame, several times per resolve, for a recording that stays in this shape.
                    ParsekLog.VerboseRateLimited("EndpointDecision",
                        "aligned-reject-points-past-" + (traj.RecordingId ?? "(null)"),
                        () => "TryGetTerminalOrbitAlignedOrbitDecision: rejected terminal-orbit match "
                            + "(points continue past the last orbit segment) "
                            + "terminalBody=" + traj.TerminalOrbitBody + " "
                            + FormatSegmentVersusPoint(traj),
                        30.0);
                    return false;
                }
            }

            bodyName = traj.TerminalOrbitBody;
            return true;
        }

        private static string FormatSegmentVersusPoint(IPlaybackTrajectory traj)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            TryGetLastEndingOrbitSegment(traj?.OrbitSegments, out OrbitSegment lastSegment);
            double pointUT = traj?.Points != null && traj.Points.Count > 0
                ? traj.Points[traj.Points.Count - 1].ut
                : double.NaN;
            return string.Format(ic,
                "segmentEndUT={0:F3} lastPointUT={1:F3} gap={2:F3}s",
                lastSegment.endUT, pointUT, pointUT - lastSegment.endUT);
        }

        private static bool HasRecordedTerminalOrbit(IPlaybackTrajectory traj)
        {
            return traj != null
                && !string.IsNullOrEmpty(traj.TerminalOrbitBody)
                && traj.TerminalOrbitSemiMajorAxis > 0.0;
        }

        private static void LogEndpointDecision(
            string action,
            string context,
            Recording rec,
            RecordingEndpointPhase phaseBefore,
            string bodyBefore,
            RecordingEndpointPhase phaseAfter,
            string bodyAfter,
            bool changed,
            bool resolved,
            bool skippedPersisted = false)
        {
            string safeContext = string.IsNullOrEmpty(context) ? "unspecified" : context;
            string beforeBody = string.IsNullOrEmpty(bodyBefore) ? "(none)" : bodyBefore;
            string afterBody = string.IsNullOrEmpty(bodyAfter) ? "(none)" : bodyAfter;
            string status;
            if (skippedPersisted)
                status = "kept-persisted";
            else if (!resolved)
                status = "cleared";
            else
                status = "resolved";

            ParsekLog.Verbose("EndpointDecision",
                $"{action}: context={safeContext} rec={rec.RecordingId} " +
                $"before=({phaseBefore},{beforeBody}) after=({phaseAfter},{afterBody}) " +
                $"status={status} changed={changed}");
        }
    }
}
