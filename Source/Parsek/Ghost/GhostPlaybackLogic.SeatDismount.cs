using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Seat dismount handoff: a kerbal leaving an external command seat (or a claw letting a kerbal
    // go) is recorded as an EVA branch one frame after the undock (DeferredEvaBranch), so the
    // parent recording ends one recorded frame after the Decoupled event of the kerbal part. The
    // parent ghost keeps that part drawn until its end and the EVA ghost starts with no settle,
    // so the kerbal is never blank between the seat and his EVA ghost
    // (todo SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24). No recorded UT moves.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// How close to its recording's end a kerbal part's Decoupled event must be for the part
        /// to stay drawn until the ghost ends. The span is the one frame DeferredEvaBranch waits
        /// (one or two 0.02 s physics steps, up to 0.04 s measured on a loaded machine), with
        /// headroom for a long frame.
        /// </summary>
        internal const double SeatDismountEndWindowSeconds = 0.2;

        /// <summary>
        /// The EVA ghost's first sample must be reached within this long of the parent's end for
        /// the spawn to count as the dismount handoff (a later first spawn, after warp or a time
        /// jump, has no parent ghost drawing the kerbal and keeps the settle).
        /// </summary>
        internal const double SeatDismountSpawnWindowSeconds = 1.0;

        /// <summary>Pure: a Decoupled event of a kerbal part at most
        /// <see cref="SeatDismountEndWindowSeconds"/> before <paramref name="recordingEndUT"/>.</summary>
        internal static bool IsKerbalDismountAtRecordingEnd(PartEvent evt, double recordingEndUT)
        {
            if (evt.eventType != PartEventType.Decoupled || evt.partPersistentId == 0u) return false;
            if (!IsSplashKerbalPartName(evt.partName)) return false;
            double lead = recordingEndUT - evt.ut;
            return lead >= 0.0 && lead <= SeatDismountEndWindowSeconds;
        }

        /// <summary>
        /// Pure: the kerbal part a trajectory decouples in its last
        /// <see cref="SeatDismountEndWindowSeconds"/> (the dismount its recording ends on), or 0.
        /// Events are in UT order; the walk stops at the first one before the window.
        /// </summary>
        internal static uint ResolveHeldDismountKerbalPart(IPlaybackTrajectory traj)
        {
            List<PartEvent> events = traj?.PartEvents;
            if (events == null || events.Count == 0) return 0u;
            double endUT = traj.EndUT;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                PartEvent evt = events[i];
                if (endUT - evt.ut > SeatDismountEndWindowSeconds) break;
                if (IsKerbalDismountAtRecordingEnd(evt, endUT)) return evt.partPersistentId;
            }
            return 0u;
        }

        /// <summary>Binds the held dismount part at spawn (see
        /// <see cref="ResolveHeldDismountKerbalPart"/>).</summary>
        internal static void BindHeldDismountKerbalPart(GhostPlaybackState state, IPlaybackTrajectory traj)
        {
            if (state == null) return;
            state.heldDismountKerbalPartPid = ResolveHeldDismountKerbalPart(traj);
            if (state.heldDismountKerbalPartPid == 0u) return;
            ParsekLog.Verbose("GhostVisual",
                $"Seat dismount at recording end: vessel='{state.vesselName ?? "unknown"}' " +
                $"rec={state.recordingId ?? "(none)"} kerbalPartPid={state.heldDismountKerbalPartPid.ToString(CultureInfo.InvariantCulture)} " +
                $"endUT={(traj != null ? traj.EndUT.ToString("F3", CultureInfo.InvariantCulture) : "?")}: " +
                "the kerbal part stays drawn until the ghost ends");
        }

        /// <summary>Pure: whether a part event is the held dismount (its hide waits for the
        /// ghost's end).</summary>
        internal static bool IsHeldDismountEvent(GhostPlaybackState state, PartEvent evt)
            => state != null
               && state.heldDismountKerbalPartPid != 0u
               && evt.eventType == PartEventType.Decoupled
               && evt.partPersistentId == state.heldDismountKerbalPartPid;

        /// <summary>
        /// The ghost reached its end: the held kerbal part goes now, so a ghost held past its end
        /// (a watch hold) never draws the kerbal beside his EVA ghost. Idempotent.
        /// </summary>
        internal static void ReleaseHeldDismountKerbalPart(GhostPlaybackState state, int recIdx)
        {
            if (state == null || state.heldDismountKerbalPartPid == 0u || state.ghost == null) return;
            uint pid = state.heldDismountKerbalPartPid;
            Dictionary<uint, List<uint>> tree = state.partTree;
            StopFxAndAudioForSubtree(state, pid, tree);
            if (tree != null)
                HidePartSubtree(state.ghost, pid, tree);
            else
                HideGhostPart(state.ghost, pid);
            RemovePartSubtreeFromLogicalPresence(state.logicalPartIds, pid, tree);
            ParsekLog.VerboseRateLimited("GhostVisual", "seat-dismount-release-" + recIdx.ToString(CultureInfo.InvariantCulture),
                $"Seat dismount kerbal part hidden at the ghost's end: #{recIdx.ToString(CultureInfo.InvariantCulture)} " +
                $"vessel='{state.vesselName ?? "unknown"}' kerbalPartPid={pid.ToString(CultureInfo.InvariantCulture)}", 5.0);
        }

        /// <summary>
        /// Pure: the parent recording an EVA kerbal left by a seat dismount, when that parent ends
        /// on the dismount (its last moments decouple a kerbal part); null for a hatch EVA, a
        /// recording that is not an EVA kerbal, or a split of another shape.
        /// </summary>
        internal static Recording ResolveSeatDismountParent(Recording rec, RecordingTree tree)
        {
            if (rec == null || string.IsNullOrEmpty(rec.EvaCrewName) || tree?.Recordings == null) return null;
            BranchPoint split = FindBranchPointById(tree, rec.ParentBranchPointId);
            if (split == null || split.Type != BranchPointType.EVA
                || split.ParentRecordingIds == null || split.ParentRecordingIds.Count != 1)
                return null;
            if (!tree.Recordings.TryGetValue(split.ParentRecordingIds[0], out Recording parent) || parent == null)
                return null;
            return ResolveHeldDismountKerbalPart(parent) != 0u ? parent : null;
        }

        /// <summary><see cref="ResolveSeatDismountParent"/> over the committed trees.</summary>
        internal static Recording GetSeatDismountParent(Recording rec)
            => ResolveSeatDismountParent(rec, FindTreeById(RecordingStore.CommittedTrees, rec?.TreeId));

        /// <summary>Pure: the EVA ghost's first sample follows its parent's end closely enough to
        /// continue the kerbal the parent ghost drew in his seat until then.</summary>
        internal static bool IsSeatDismountHandoff(double parentEndUT, double seamUT)
            => seamUT + 1e-6 >= parentEndUT && seamUT - parentEndUT <= SeatDismountEndWindowSeconds;

        /// <summary>Pure: the frame is inside the dismount handoff window of an EVA ghost whose
        /// first sample is at <paramref name="seamUT"/>.</summary>
        internal static bool IsWithinSeatDismountSpawnWindow(double currentUT, double seamUT)
            => currentUT + 1e-6 >= seamUT && currentUT - seamUT <= SeatDismountSpawnWindowSeconds;
    }
}
