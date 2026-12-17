using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Recorded relative anchor pose resolution.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        internal bool TryResolveRecordedRelativeAnchorPose(
            RelativeSectionPlaybackTarget target,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            out RelativeAnchorResolveFailure failure)
        {
            return TryResolveRecordedRelativeAnchorPose(
                target.RecordingId,
                target.AnchorRecordingId,
                target.SectionIndex,
                targetUT,
                out pose,
                out failure,
                activeLoopTurnBack);
        }

        internal bool TryResolveRecordedRelativeAnchorPose(
            string recordingId,
            string anchorRecordingId,
            int sectionIndex,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            return TryResolveRecordedRelativeAnchorPose(
                recordingId,
                anchorRecordingId,
                sectionIndex,
                targetUT,
                out pose,
                out _,
                turnBack);
        }

        /// <summary>
        /// The recorded anchor pose of a Relative section at <paramref name="targetUT"/>. In a loop
        /// (<paramref name="turnBack"/> active) the pose is turned back with its body's spin when
        /// the recording whose body-fixed samples built it is drawn turned, so the placement sits
        /// beside its anchor as drawn (todo LOOP-BODY-FIXED-PHASE-MISMATCH).
        /// </summary>
        internal bool TryResolveRecordedRelativeAnchorPose(
            string recordingId,
            string anchorRecordingId,
            int sectionIndex,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            out RelativeAnchorResolveFailure failure,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            pose = default(ParsekFlight.RelativeAnchorPose);
            failure = default;
            if (string.IsNullOrWhiteSpace(anchorRecordingId))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.PreconditionFailed,
                    "anchor-recording-id-missing",
                    recordingId,
                    anchorRecordingId,
                    targetUT,
                    sectionIndex);
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    "anchor-recording-id-missing",
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                ParsekLog.WarnRateLimited(
                    "Anchor",
                    "recorded-relative-missing-anchor-recording-id|" +
                    (recordingId ?? "(none)") + "|" +
                    sectionIndex.ToString(CultureInfo.InvariantCulture),
                    $"recorded-relative-unresolved: reason=anchor-recording-id-missing " +
                    $"recordingId={recordingId ?? "(none)"} " +
                    $"sectionIndex={sectionIndex} ut={targetUT.ToString("R", CultureInfo.InvariantCulture)}",
                    5.0);
                return false;
            }

            anchorRecordingId = anchorRecordingId.Trim();
            if (!TryFindRelativeAnchorFocusTree(recordingId, out RecordingTree focusTree))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.Other,
                    "focus-tree-missing",
                    recordingId,
                    anchorRecordingId,
                    targetUT,
                    sectionIndex);
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    "focus-tree-missing",
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                ParsekLog.WarnRateLimited(
                    "Anchor",
                    "recorded-relative-focus-tree-missing|" + (recordingId ?? "(none)"),
                    $"recorded-relative-unresolved: reason=focus-tree-missing " +
                    $"recordingId={recordingId ?? "(none)"} " +
                    $"anchorRecordingId={anchorRecordingId} " +
                    $"ut={targetUT.ToString("R", CultureInfo.InvariantCulture)}",
                    5.0);
                return false;
            }

            var context = ParsekFlight.BuildFlightRelativeAnchorResolverContext(
                focusTree,
                recordingId,
                ParsekScenario.Instance?.ActiveReFlySessionMarker);
            // Default, so never a Relative one, when the caller names no section.
            TrackSection focusSection = default(TrackSection);
            if (focusTree.Recordings != null
                && focusTree.Recordings.TryGetValue(recordingId, out Recording focusRecording)
                && focusRecording?.TrackSections != null
                && sectionIndex >= 0 && sectionIndex < focusRecording.TrackSections.Count)
                focusSection = focusRecording.TrackSections[sectionIndex];
            HashSet<string> visited = recordedRelativeAnchorVisited;
            visited.Clear();
            bool resolved;
            AnchorPose anchorPose;
            try
            {
                resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                    RelativeAnchorCoastArc.ContextForSection(context, focusSection),
                    anchorRecordingId,
                    targetUT,
                    visited,
                    out anchorPose,
                    out failure);
                if (RelativeAnchorCoastArc.AnswerChanged(context, focusSection, resolved,
                        out RelativeAnchorResolverContext settled))
                {
                    visited.Clear();
                    resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                        settled, anchorRecordingId, targetUT, visited, out anchorPose, out failure);
                }
            }
            finally
            {
                visited.Clear();
            }

            if (!resolved)
            {
                if (!failure.HasFailure)
                {
                    failure = RelativeAnchorResolveFailure.Create(
                        RelativeAnchorResolveOutcome.Other,
                        "resolver-unresolved",
                        recordingId,
                        anchorRecordingId,
                        targetUT,
                        sectionIndex);
                }
                string reason = RelativeAnchorResolveFailure.ReasonOrFallback(
                    failure,
                    "resolver-unresolved");
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    reason,
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                return false;
            }

            pose.worldPos = anchorPose.WorldPos;
            pose.worldRotation = anchorPose.WorldRotation;
            TurnRecordedAnchorPoseBack(turnBack, anchorPose, recordingId,
                ref pose.worldPos, ref pose.worldRotation);
            pose.fromRecordedTrajectory = true;
            GhostRenderTrace.EmitRelativeResolver(
                recordingId,
                -1,
                Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                targetUT,
                "recorded-anchor-pose",
                "resolved",
                0u,
                anchorRecordingId,
                success: true,
                fromRecordedTrajectory: true,
                anchorPosition: pose.worldPos,
                anchorRotation: pose.worldRotation,
                localOffset: Vector3d.zero,
                outputPosition: pose.worldPos);
            return true;
        }

        internal static bool TryFindRelativeAnchorFocusTree(
            string recordingId,
            out RecordingTree focusTree)
        {
            focusTree = null;
            if (string.IsNullOrEmpty(recordingId))
                return false;

            List<RecordingTree> committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    RecordingTree tree = committedTrees[i];
                    if (tree?.Recordings != null
                        && tree.Recordings.ContainsKey(recordingId))
                    {
                        focusTree = tree;
                        return true;
                    }
                }
            }

            RecordingTree pending = PendingTreeSlot.HasPendingTree
                ? PendingTreeSlot.PendingTree
                : null;
            if (pending?.Recordings != null && pending.Recordings.ContainsKey(recordingId))
            {
                focusTree = pending;
                return true;
            }

            return false;
        }
    }
}
