using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Body-pose read seam for recorded-anchor playback. The live implementation
    /// walks <c>FlightGlobals.Bodies</c> and reads
    /// <c>CelestialBody.GetWorldSurfacePosition</c> / <c>bodyTransform.rotation</c>;
    /// injecting a deterministic stand-in makes the selection, interpolation, and
    /// RELATIVE-frame composition around it exercisable headless. Implementations
    /// return false when the body (or its transform) is unavailable; the caller
    /// then yields the same non-finite position / identity rotation the live path
    /// has always produced for an unknown body.
    /// </summary>
    internal interface IAnchorBodyPoseSource
    {
        bool TryGetSurfaceWorldPosition(
            string bodyName,
            double latitude,
            double longitude,
            double altitude,
            out Vector3d worldPos);

        bool TryGetBodyWorldRotation(string bodyName, out Quaternion rotation);

        /// <summary>The body facts an anchor's coast arc needs (<see cref="CoastArc"/>).</summary>
        bool TryGetCoastArcBody(string bodyName, out CoastArcBody body);
    }

    internal static class RecordedRelativeAnchorPoseResolver
    {
        private static readonly IAnchorBodyPoseSource LiveBodyPoseSource =
            new FlightGlobalsBodyPoseSource();

        /// <summary>
        /// Test-only override for <see cref="LiveBodyPoseSource"/>. Null in
        /// production; set by headless tests and cleared by
        /// <see cref="ResetForTesting"/>.
        /// </summary>
        internal static IAnchorBodyPoseSource BodyPoseSourceForTesting;

        private static readonly CoastArcBodyLookup CoastArcBodies = TryGetCoastArcBody;

        private static bool TryGetCoastArcBody(string bodyName, out CoastArcBody body)
        {
            return ActiveBodyPoseSource.TryGetCoastArcBody(bodyName, out body);
        }

        private static IAnchorBodyPoseSource ActiveBodyPoseSource =>
            BodyPoseSourceForTesting ?? LiveBodyPoseSource;

        internal static void ResetForTesting()
        {
            BodyPoseSourceForTesting = null;
        }

        internal static bool TryResolveSectionAnchorPose(
            Recording focusRecording,
            TrackSection section,
            double ut,
            out AnchorPose pose)
        {
            return TryResolveSectionAnchorPose(
                focusRecording,
                section,
                ut,
                out pose,
                out _);
        }

        internal static bool TryResolveSectionAnchorPose(
            Recording focusRecording,
            TrackSection section,
            double ut,
            out AnchorPose pose,
            out RelativeAnchorResolveFailure failure)
        {
            pose = default;
            failure = default;
            if (focusRecording == null)
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.PreconditionFailed,
                    "anchor-recording-null",
                    null,
                    null,
                    ut);
                return false;
            }
            if (section.referenceFrame != ReferenceFrame.Relative)
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.PreconditionFailed,
                    "anchor-section-frame-unknown",
                    focusRecording.RecordingId,
                    null,
                    ut);
                return false;
            }
            if (string.IsNullOrWhiteSpace(section.anchorRecordingId))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.PreconditionFailed,
                    "anchor-recording-id-missing",
                    focusRecording.RecordingId,
                    section.anchorRecordingId,
                    ut);
                return false;
            }
            if (!TryBuildContext(focusRecording, out RelativeAnchorResolverContext context))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.Other,
                    "focus-tree-missing",
                    focusRecording.RecordingId,
                    section.anchorRecordingId,
                    ut);
                return false;
            }

            bool resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                RelativeAnchorCoastArc.ContextForSection(context, section),
                section.anchorRecordingId.Trim(),
                ut,
                new HashSet<string>(StringComparer.Ordinal),
                out pose,
                out failure);
            if (RelativeAnchorCoastArc.AnswerChanged(context, section, resolved,
                    out RelativeAnchorResolverContext settled))
                resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                    settled, section.anchorRecordingId.Trim(), ut,
                    new HashSet<string>(StringComparer.Ordinal), out pose, out failure);
            if (resolved)
                pose = RelativeAnchorResolver.SettleOnOwnSamples(context, section, ut, pose);
            return resolved;
        }

        internal static bool TryFindFocusRecording(
            IPlaybackTrajectory trajectory,
            out Recording recording)
        {
            recording = null;
            if (trajectory is Recording direct)
            {
                recording = direct;
                return true;
            }

            return TryFindRecordingById(trajectory?.RecordingId, out recording);
        }

        private static bool TryBuildContext(
            Recording focusRecording,
            out RelativeAnchorResolverContext context)
        {
            context = default;
            if (focusRecording == null || string.IsNullOrEmpty(focusRecording.RecordingId))
                return false;
            if (!TryFindFocusTree(focusRecording, out RecordingTree focusTree))
                return false;

            context = new RelativeAnchorResolverContext(
                focusTree,
                focusRecordingId: focusRecording.RecordingId,
                focusTreeId: focusTree?.Id,
                activeReFlyMarker: ParsekScenario.Instance?.ActiveReFlySessionMarker,
                pendingTree: PendingTreeSlot.HasPendingTree ? PendingTreeSlot.PendingTree : null,
                absoluteWorldPositionResolver: ResolveAbsoluteWorldPosition,
                bodyWorldRotationResolver: ResolveBodyWorldRotation,
                orbitalCheckpointPoseResolver: ParsekFlight.TryResolveOrbitalCheckpointAnchorPose,
                // Logistics route live-anchor bind (Step 1): map-presence / KSC
                // playback binds the anchor pose to the live launch-matched vessel
                // when its craft is loaded, so a looped delivery ghost tracks the
                // live station rather than its recorded Mun position. The delegate
                // is FLIGHT/MAP/TS-safe and guid-gated; null headless.
                tryResolveLiveLaunchMatchedAnchorPose:
                    ParsekFlight.LiveLaunchMatchedAnchorFor(focusRecording.RecordingId),
                coastArcBodies: CoastArcBodies);
            return true;
        }

        private static bool TryFindFocusTree(
            Recording focusRecording,
            out RecordingTree focusTree)
        {
            focusTree = null;
            List<RecordingTree> committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    RecordingTree tree = committedTrees[i];
                    if (tree?.Recordings == null)
                        continue;
                    if ((!string.IsNullOrEmpty(focusRecording.TreeId)
                            && string.Equals(tree.Id, focusRecording.TreeId, StringComparison.Ordinal))
                        || tree.Recordings.ContainsKey(focusRecording.RecordingId))
                    {
                        focusTree = tree;
                        return true;
                    }
                }
            }

            RecordingTree pending = PendingTreeSlot.HasPendingTree
                ? PendingTreeSlot.PendingTree
                : null;
            if (pending?.Recordings != null
                && (pending.Recordings.ContainsKey(focusRecording.RecordingId)
                    || (!string.IsNullOrEmpty(focusRecording.TreeId)
                        && string.Equals(pending.Id, focusRecording.TreeId, StringComparison.Ordinal))))
            {
                focusTree = pending;
                return true;
            }

            return false;
        }

        private static bool TryFindRecordingById(
            string recordingId,
            out Recording recording)
        {
            recording = null;
            if (string.IsNullOrEmpty(recordingId))
                return false;

            List<RecordingTree> committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    RecordingTree tree = committedTrees[i];
                    if (tree?.Recordings != null
                        && tree.Recordings.TryGetValue(recordingId, out recording)
                        && recording != null)
                    {
                        return true;
                    }
                }
            }

            RecordingTree pending = PendingTreeSlot.HasPendingTree
                ? PendingTreeSlot.PendingTree
                : null;
            if (pending?.Recordings != null
                && pending.Recordings.TryGetValue(recordingId, out recording)
                && recording != null)
            {
                return true;
            }

            // [ERS-exempt] Recorded-anchor playback resolves an exact
            // recording id for map/KSC diagnostics. ERS filtering would hide
            // NotCommitted active Re-Fly attempts, which are valid focus or
            // anchor records during the session.
            IReadOnlyList<Recording> committedRecordings = PlaybackRows.All;
            if (committedRecordings != null)
            {
                for (int i = 0; i < committedRecordings.Count; i++)
                {
                    Recording candidate = committedRecordings[i];
                    if (candidate != null
                        && string.Equals(candidate.RecordingId, recordingId, StringComparison.Ordinal))
                    {
                        recording = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Absolute-frame world position for a recorded point. ONLY valid for
        /// Absolute / body-fixed points: in a RELATIVE section the
        /// latitude / longitude / altitude fields carry anchor-local Cartesian
        /// METRE offsets, and feeding those to a surface-position read puts the
        /// ghost deep inside the planet. Relative sections resolve through
        /// <c>RelativeAnchorResolver.TryResolveRelativeSectionPose</c> instead.
        /// </summary>
        internal static Vector3d ResolveAbsoluteWorldPosition(TrajectoryPoint point)
        {
            return ActiveBodyPoseSource.TryGetSurfaceWorldPosition(
                point.bodyName,
                point.latitude,
                point.longitude,
                point.altitude,
                out Vector3d worldPos)
                ? worldPos
                : new Vector3d(double.NaN, double.NaN, double.NaN);
        }

        internal static Quaternion ResolveBodyWorldRotation(TrajectoryPoint point)
        {
            return ActiveBodyPoseSource.TryGetBodyWorldRotation(point.bodyName, out Quaternion rotation)
                ? rotation
                : Quaternion.identity;
        }

        /// <summary>
        /// Live body-pose read. Behaviour-identical to the inline FlightGlobals
        /// reads this seam replaced: an unresolvable body yields false so the
        /// caller returns NaN / identity.
        /// </summary>
        private sealed class FlightGlobalsBodyPoseSource : IAnchorBodyPoseSource
        {
            public bool TryGetSurfaceWorldPosition(
                string bodyName,
                double latitude,
                double longitude,
                double altitude,
                out Vector3d worldPos)
            {
                worldPos = default;
                CelestialBody body = ResolveBody(bodyName);
                if (body == null)
                    return false;

                worldPos = body.GetWorldSurfacePosition(latitude, longitude, altitude);
                return true;
            }

            public bool TryGetBodyWorldRotation(string bodyName, out Quaternion rotation)
            {
                rotation = Quaternion.identity;
                CelestialBody body = ResolveBody(bodyName);
                if (body == null || body.bodyTransform == null)
                    return false;

                rotation = body.bodyTransform.rotation;
                return true;
            }

            public bool TryGetCoastArcBody(string bodyName, out CoastArcBody coastBody)
            {
                CelestialBody body = ResolveBody(bodyName);
                coastBody = body == null
                    ? default(CoastArcBody)
                    : new CoastArcBody(body.position, body.gravParameter, body.angularVelocity);
                return body != null;
            }
        }

        // Same lookup as ParsekFlight.FindBodyForAnchorResolver, kept here because the nested
        // pose source reads it: a call from that type to ParsekFlight would add a backward
        // Ghost -> Controllers type pair to the architecture graph.
        private static CelestialBody ResolveBody(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;

            try
            {
                // Runs several times per anchor resolve, every frame: a plain loop, no predicate closure.
                List<CelestialBody> bodies = FlightGlobals.Bodies;
                for (int i = 0; bodies != null && i < bodies.Count; i++)
                {
                    CelestialBody candidate = bodies[i];
                    if (candidate != null && candidate.name == bodyName)
                        return candidate;
                }
                return null;
            }
            catch (TypeInitializationException)
            {
                return null;
            }
        }
    }
}
