using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The parts of a Destroyed ending that other recordings carry on (todo
    /// BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP). When a vessel loses its root part, stock turns
    /// every child of the root into a new vessel (<c>Part.Die</c> calls <c>Part.decouple</c>) and the
    /// old vessel is gone, so its recording ends Destroyed while most of the ship flies on in the
    /// recordings the breakup's branch point opens. Only the parts none of them has explode. Asked
    /// when a breakup ends a ghost, never per frame.
    /// </summary>
    internal static class BreakupCarriedParts
    {
        /// <summary>How long before the end the breakup may have begun: the crash coalescer dates a
        /// branch point by its first joint break and gathers for half a second.</summary>
        internal const double MinWindowSeconds = 0.5;

        /// <summary>Room for the physics tick between a window's last break and the vessel's end.</summary>
        internal const double SlackSeconds = 0.1;

        /// <summary>
        /// The recorded part ids of <paramref name="ended"/>'s ship that a piece of the same tree,
        /// split off where the recording ends, carries on. Null when there are none: the whole ship
        /// explodes. Part ids are baked into the craft file, so only pieces hanging off a branch
        /// point of this very recording are compared, never another launch.
        /// <paramref name="shipsOnly"/> leaves out the pieces that are debris.
        /// </summary>
        internal static HashSet<uint> Find(
            Recording ended, RecordingTree tree, out int pieces, bool shipsOnly = false)
        {
            pieces = 0;
            if (ended == null || ended.TerminalStateValue != TerminalState.Destroyed
                || tree?.BranchPoints == null || tree.Recordings == null)
                return null;

            HashSet<string> splits = null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && !string.IsNullOrEmpty(bp.Id) && IsSplitAtEnd(bp, ended))
                    (splits ?? (splits = new HashSet<string>(StringComparer.Ordinal))).Add(bp.Id);
            }
            if (splits == null)
                return null;

            HashSet<uint> carried = null;
            foreach (Recording piece in tree.Recordings.Values)
            {
                if (piece == null || ReferenceEquals(piece, ended)
                    || string.IsNullOrEmpty(piece.ParentBranchPointId) || !splits.Contains(piece.ParentBranchPointId)
                    || !(shipsOnly ? SeamCarry.IsShipPiece(piece) : SeamCarry.IsDrawnPiece(piece)))
                    continue;
                List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(
                    piece.GhostVisualSnapshot ?? piece.VesselSnapshot);
                if (parts.Count == 0)
                    continue;
                pieces++;
                (carried ?? (carried = new HashSet<uint>())).UnionWith(parts);
            }
            return carried;
        }

        private static bool IsSplitAtEnd(BranchPoint bp, Recording ended)
        {
            if (!string.Equals(ended.ChildBranchPointId, bp.Id, StringComparison.Ordinal)
                && (bp.ParentRecordingIds == null || !bp.ParentRecordingIds.Contains(ended.RecordingId)))
                return false;
            return IsSplitAtEnd(bp.Type, bp.UT, ended.EndUT, Math.Max(bp.CoalesceWindow, bp.BreakupDuration));
        }

        /// <summary>Whether a split of this kind and date is where a recording that ended Destroyed ended.</summary>
        internal static bool IsSplitAtEnd(BranchPointType type, double splitUT, double endUT, double windowSeconds)
        {
            if (type != BranchPointType.Breakup && type != BranchPointType.JointBreak
                && type != BranchPointType.Undock && type != BranchPointType.EVA)
                return false;
            double beforeEnd = endUT - splitUT;
            return beforeEnd >= -SlackSeconds && beforeEnd <= Math.Max(MinWindowSeconds, windowSeconds) + SlackSeconds;
        }

        /// <summary><see cref="Find"/> for a ghost that is about to explode, by its row's trajectory:
        /// a further ship of a looped flight and a launch aimed anew answer as the recording they
        /// replay.</summary>
        internal static HashSet<uint> OfEnding(IPlaybackTrajectory traj)
        {
            HashSet<uint> carried = FindOf(traj, shipsOnly: false, out Recording ended, out int pieces);
            if (carried != null)
                ParsekLog.VerboseRateLimited("ExplosionFx", "breakup-carried-" + ended.RecordingId,
                    "Breakup ending: rec=" + ended.RecordingId + " \"" + (ended.VesselName ?? "?") + "\" endUT="
                    + ended.EndUT.ToString("F2", CultureInfo.InvariantCulture) + " goes on in pieces="
                    + pieces.ToString(CultureInfo.InvariantCulture) + " carriedParts="
                    + carried.Count.ToString(CultureInfo.InvariantCulture) + "; only the other parts explode", 10.0);
            return carried;
        }

        /// <summary>The parts the ships it broke into carry on, without those of debris: what the ended
        /// ghost shows until their ghosts are drawn (<see cref="SeamCarry"/>). Null when no ship goes on.</summary>
        internal static HashSet<uint> OfNextShips(IPlaybackTrajectory traj)
            => FindOf(traj, shipsOnly: true, out _, out _);

        private static HashSet<uint> FindOf(
            IPlaybackTrajectory traj, bool shipsOnly, out Recording ended, out int pieces)
        {
            ended = null;
            pieces = 0;
            if (traj == null || traj.TerminalStateValue != TerminalState.Destroyed
                || string.IsNullOrEmpty(traj.RecordingId))
                return null;
            string id = ShipRowId.Recorded(traj.RecordingId);
            RecordingTree tree = FindTree(traj as Recording, id);
            return tree != null && tree.Recordings.TryGetValue(id, out ended)
                ? Find(ended, tree, out pieces, shipsOnly) : null;
        }

        private static RecordingTree FindTree(Recording rec, string recordingId)
        {
            if (rec != null)
                return RecordingStore.FindCommittedTreeOf(rec);
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; i < trees.Count; i++)
                if (trees[i]?.Recordings != null && trees[i].Recordings.ContainsKey(recordingId))
                    return trees[i];
            return null;
        }
    }
}
