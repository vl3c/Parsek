using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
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
            // The live-launch-matched bind (ParsekFlight.TryResolveLiveLaunchMatchedAnchorPoseForResolver)
            // reads the start station where the recording had it at targetUT (StartStationPhase).
            StartStationPhase outerStartStation = resolvingStartStation;
            resolvingStartStation = turnBack.StartStation;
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
                resolvingStartStation = outerStartStation;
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

        /// <summary>
        /// The live-launch-matched anchor bind of a station ladder route's docking ship
        /// (<see cref="StartStationPhase"/>): when the bound live vessel is the route's start
        /// station, moves <paramref name="worldPos"/> along the station's own orbit by
        /// <see cref="StartStationPhase.LeadSeconds"/> (its orbit position at now + lead less
        /// the one at now), so the anchor stands where the recording had the station at
        /// <paramref name="recordedUT"/>. Rung 1 with no skew reads a lead near 0 (the live
        /// station is at its recorded phase); rung 4 reads the stations' phase gap (LSD-7: about
        /// 162 s, 30 degrees, 357 km). The attitude stays the live one. Identity for every other
        /// resolve, a lead under 1 ms or an orbit that does not resolve.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void ApplyStartStationLead(uint anchorPid, double recordedUT, ref Vector3d worldPos)
        {
            StartStationPhase phase = resolvingStartStation;
            if (!phase.IsSet || anchorPid != phase.Pid)
                return;
            double now = Planetarium.GetUniversalTime();
            double lead = phase.LeadSeconds(recordedUT, now);
            if (System.Math.Abs(lead) < LoopTurnBack.MinSeconds)
                return;
            Vessel v = FlightRecorder.FindVesselByPid(anchorPid);
            Orbit orbit = v != null ? v.orbit : null;
            if (orbit == null || orbit.referenceBody == null)
                return;
            Vector3d delta = (orbit.getRelativePositionAtUT(now + lead) - orbit.getRelativePositionAtUT(now)).xzy;
            if (!ParsekFlight.IsFiniteVector3d(delta))
                return;
            worldPos += delta;
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "start-station-lead|" + anchorPid.ToString(CultureInfo.InvariantCulture),
                    "start station read where the recording had it: pid=" + anchorPid.ToString(CultureInfo.InvariantCulture)
                        + " recordedUT=" + recordedUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " ut=" + now.ToString("F2", CultureInfo.InvariantCulture)
                        + " bias=" + phase.BiasSeconds.ToString("F2", CultureInfo.InvariantCulture)
                        + "s lead=" + lead.ToString("F2", CultureInfo.InvariantCulture)
                        + "s moved=" + delta.magnitude.ToString("F1", CultureInfo.InvariantCulture) + "m",
                    5.0);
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
