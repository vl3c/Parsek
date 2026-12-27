using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Seat dismount handoff: a kerbal leaving an external command seat (or a claw letting a kerbal
    // go) is recorded as an EVA branch one frame after the undock (DeferredEvaBranch), so the
    // parent recording ends one recorded frame after the Decoupled event of the kerbal part. The
    // parent ghost keeps that part drawn until its end and the EVA ghost starts with no settle,
    // so the kerbal is never blank between the seat and his EVA ghost
    // (todo SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24). A parent ghost carried on past its end until the
    // ship's next piece is drawn (SeamCarry) lets the kerbal go when his EVA ghost is drawn
    // (todo SEAT-DISMOUNT-KERBAL-TWICE). The hold reads the recording's own EVA split,
    // never the event alone: a crash that throws a seated kerbal also decouples his part near the
    // end, and his own ghost is drawn from the break. No recorded UT moves.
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
        /// <see cref="SeatDismountEndWindowSeconds"/>, or 0. Events are in UT order; the walk
        /// stops at the first one before the window. This alone is not a dismount: a crash that
        /// throws a seated kerbal also writes a Decoupled kerbal event (the joint break) and can end
        /// the recording within the window (see <see cref="ClassifyHeldDismount"/>).
        /// </summary>
        internal static uint FindKerbalDecoupledAtRecordingEnd(IPlaybackTrajectory traj)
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

        internal const string HeldDismountHeld = "held";
        internal const string HeldDismountNoKerbalDecouple = "no-kerbal-decouple";
        internal const string HeldDismountDestroyedTerminal = "destroyed-terminal";
        internal const string HeldDismountNoRecording = "no-recording";
        internal const string HeldDismountNoTree = "no-tree";
        internal const string HeldDismountNotEvaSplit = "not-eva-split";
        internal const string HeldDismountNoEvaChild = "no-eva-child";

        /// <summary>
        /// Pure: whether the trajectory's ghost keeps a kerbal part drawn until its end. Held only
        /// when the recording ends on that kerbal's dismount: a Decoupled event of a kerbal part in
        /// the last <see cref="SeatDismountEndWindowSeconds"/>, no Destroyed ending, and the
        /// recording's child branch point is an EVA split with this recording as its one parent
        /// and an EVA kerbal child that is this kerbal (his snapshot carries the part, when it
        /// is there to read). The same structure <see cref="ResolveSeatDismountParent"/> reads on
        /// the child side. A crash that throws a seated kerbal (Breakup / JointBreak branch, or a
        /// Destroyed ending) is refused: his own ghost is drawn from the break, so the part hides
        /// at its event. Returns the reason token; <paramref name="kerbalPartPid"/> is the held part
        /// (0 unless held) and <paramref name="evaChildId"/> the EVA child's recording id.
        /// </summary>
        internal static string ClassifyHeldDismount(
            IPlaybackTrajectory traj, RecordingTree tree, out uint kerbalPartPid, out string evaChildId)
        {
            kerbalPartPid = 0u;
            evaChildId = null;
            uint pid = FindKerbalDecoupledAtRecordingEnd(traj);
            if (pid == 0u) return HeldDismountNoKerbalDecouple;
            if (traj.TerminalStateValue == TerminalState.Destroyed) return HeldDismountDestroyedTerminal;
            Recording rec = ResolveNozzleGlowHistoryRecording(traj);
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return HeldDismountNoRecording;
            if (tree?.Recordings == null) return HeldDismountNoTree;
            BranchPoint split = FindBranchPointById(tree, rec.ChildBranchPointId);
            if (split == null || split.Type != BranchPointType.EVA
                || split.ParentRecordingIds == null || split.ParentRecordingIds.Count != 1
                || split.ParentRecordingIds[0] != rec.RecordingId)
                return HeldDismountNotEvaSplit;
            foreach (Recording child in tree.Recordings.Values)
            {
                if (child == null || child.ParentBranchPointId != split.Id
                    || string.IsNullOrEmpty(child.EvaCrewName))
                    continue;
                if (!EvaChildCarriesKerbalPart(child, pid)) continue;
                kerbalPartPid = pid;
                evaChildId = child.RecordingId;
                return HeldDismountHeld;
            }
            return HeldDismountNoEvaChild;
        }

        /// <summary>Pure: the EVA child's snapshot carries the kerbal part (the part keeps its
        /// persistentId when it leaves the seat as his own vessel); a child with no readable
        /// snapshot part ids is taken on the branch structure alone.</summary>
        internal static bool EvaChildCarriesKerbalPart(Recording child, uint kerbalPartPid)
        {
            ConfigNode snapshot = child?.GhostVisualSnapshot ?? child?.VesselSnapshot;
            List<uint> pids = VesselSnapshotOps.CollectPartPersistentIds(snapshot);
            return pids.Count == 0 || pids.Contains(kerbalPartPid);
        }

        /// <summary>The player's committed tree of a trajectory's recording (a window is unwrapped);
        /// null for a trajectory that is no <see cref="Recording"/>, such as another
        /// timeline's.</summary>
        internal static RecordingTree GetHeldDismountTree(IPlaybackTrajectory traj)
            => FindTreeById(RecordingStore.CommittedTrees, ResolveNozzleGlowHistoryRecording(traj)?.TreeId);

        /// <summary>Binds the held dismount part at spawn, over the committed trees.</summary>
        internal static void BindHeldDismountKerbalPart(GhostPlaybackState state, IPlaybackTrajectory traj)
        {
            if (state == null) return;
            if (FindKerbalDecoupledAtRecordingEnd(traj) == 0u)
            {
                state.heldDismountKerbalPartPid = 0u;
                state.heldDismountEvaRecordingId = null;
                return;
            }
            BindHeldDismountKerbalPart(state, traj, GetHeldDismountTree(traj));
        }

        /// <summary>Binds the held dismount part at spawn (see
        /// <see cref="ClassifyHeldDismount"/>).</summary>
        internal static void BindHeldDismountKerbalPart(GhostPlaybackState state, IPlaybackTrajectory traj, RecordingTree tree)
        {
            if (state == null) return;
            string reason = ClassifyHeldDismount(traj, tree, out uint pid, out string evaChildId);
            state.heldDismountKerbalPartPid = pid;
            state.heldDismountEvaRecordingId = evaChildId;
            if (reason == HeldDismountNoKerbalDecouple) return;
            string endUT = traj != null ? traj.EndUT.ToString("F3", CultureInfo.InvariantCulture) : "?";
            if (pid == 0u)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"Seat dismount not held: vessel='{state.vesselName ?? "unknown"}' " +
                    $"rec={state.recordingId ?? "(none)"} endUT={endUT} reason={reason}: " +
                    "a kerbal part decouples at the recording's end but the recording does not end on " +
                    "his EVA split, so the part hides at its event");
                return;
            }
            ParsekLog.Verbose("GhostVisual",
                $"Seat dismount at recording end: vessel='{state.vesselName ?? "unknown"}' " +
                $"rec={state.recordingId ?? "(none)"} kerbalPartPid={pid.ToString(CultureInfo.InvariantCulture)} " +
                $"evaRec={evaChildId ?? "(none)"} endUT={endUT}: " +
                "the kerbal part stays drawn until his own ghost is or this one ends");
        }

        /// <summary>Pure: whether a part event is the held dismount (its hide waits for the
        /// ghost's end).</summary>
        internal static bool IsHeldDismountEvent(GhostPlaybackState state, PartEvent evt)
            => state != null
               && state.heldDismountKerbalPartPid != 0u
               && evt.eventType == PartEventType.Decoupled
               && evt.partPersistentId == state.heldDismountKerbalPartPid;

        /// <summary>
        /// The ghost reached its end, or his EVA ghost is drawn while this one is carried past it: the
        /// held kerbal part goes now, so a ghost drawn past its end (a seam, a watch hold) never
        /// shows the kerbal beside his EVA ghost. <paramref name="when"/> words the log line. Idempotent.
        /// </summary>
        internal static void ReleaseHeldDismountKerbalPart(
            GhostPlaybackState state, int recIdx, string when = "at the ghost's end")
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
                $"Seat dismount kerbal part hidden {when}: #{recIdx.ToString(CultureInfo.InvariantCulture)} " +
                $"vessel='{state.vesselName ?? "unknown"}' kerbalPartPid={pid.ToString(CultureInfo.InvariantCulture)}", 5.0);
        }

        /// <summary>
        /// Pure: the parent recording an EVA kerbal left by a seat dismount, when that parent ends
        /// on his dismount (<see cref="ClassifyHeldDismount"/> holds the part for this EVA child);
        /// null for a hatch EVA, a recording that is not an EVA kerbal, or a split of another shape.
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
            ClassifyHeldDismount(parent, tree, out uint pid, out string evaChildId);
            return pid != 0u && evaChildId == ShipRowId.Recorded(rec.RecordingId) ? parent : null;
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
