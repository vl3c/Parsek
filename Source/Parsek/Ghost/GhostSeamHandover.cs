using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Why a chain seam builds the next piece's ghost instead of taking over the one already
    /// drawn (<see cref="GhostSeamHandover"/>); <see cref="None"/> = it is taken over.
    /// </summary>
    internal enum GhostSeamRefusal
    {
        None = 0,
        // The pair of recordings (GhostSeamHandover.DecidePair).
        NoResolver,
        NoDirectPredecessor,
        SideBranch,
        ReFlyFork,
        OtherVessel,
        EvaKerbal,
        SeatDismount,
        PredecessorHasEnding,
        Looped,
        ParentAnchorDiffers,
        TimeGap,
        TimeOverlap,
        NoStartSnapshot,
        SnapshotDiffers,
        JointTurnsDiffer,
        // The ghosts at the seam (GhostSeamHandover.DecideLive).
        PredecessorNotBuilt,
        PredecessorStillPlaying,
        PredecessorSnapshotReplaced,
        PredecessorIsLoopCopy,
        PredecessorExploded,
        PredecessorSimplified,
        ActivationHold,
        // The transfer itself threw; the next piece was built instead.
        TransferFailed,
    }

    /// <summary>What <see cref="GhostSeamHandover.DecidePair"/> reads of two recordings.</summary>
    internal struct GhostSeamPairFacts
    {
        public bool hasDirectPredecessor;
        public bool primaryBranch;
        public bool reFlyFork;
        public bool sameLaunch;
        public bool evaKerbal;
        public bool seatDismount;
        public bool predecessorHasEnding;
        public bool looped;
        public bool sameParentAnchor;
        // The successor's first drawn UT minus the predecessor's end, seconds.
        public double gapSeconds;
        public bool bothHaveStartSnapshots;
        public bool snapshotsEqual;
        // A docked part turns in the successor that never turns in the predecessor, whose ghost
        // therefore has no joint for it (JointTurn.CoveredBy).
        public bool newJointTurns;
    }

    /// <summary>What <see cref="GhostSeamHandover.DecideLive"/> reads of the predecessor's ghost.</summary>
    internal struct GhostSeamLiveFacts
    {
        public bool predecessorBuilt;
        public bool predecessorEnded;
        public bool predecessorSnapshotCurrent;
        public bool predecessorIsLoopCopy;
        public bool predecessorExploded;
        public bool predecessorSimplified;
        public bool successorHeldHidden;
    }

    /// <summary>The host's answer for one seam: who the predecessor is and whether the pair may
    /// be handed over, with the snapshot the predecessor's ghost must have been built from.</summary>
    internal struct GhostSeamPair
    {
        public int predecessorIndex;
        public GhostSeamRefusal refusal;
        public ConfigNode predecessorSnapshot;

        public static GhostSeamPair Refused(GhostSeamRefusal refusal, int predecessorIndex = -1)
            => new GhostSeamPair { predecessorIndex = predecessorIndex, refusal = refusal };
    }

    /// <summary>
    /// The decision whether the ghost of an ended chain piece becomes the ghost of the next piece
    /// (todo SEAM-GHOST-HANDOVER). Two pieces of one recorded flight carry the same launch
    /// snapshot, so building the second one repeats the first one's work in the frame of the
    /// seam. Pure and free of every other Parsek type. Every check fails closed: a refused seam
    /// builds the next ghost, which is what every seam did before.
    /// </summary>
    internal static class GhostSeamHandover
    {
        /// <summary>The largest distance, seconds, between one piece's end and the next one's
        /// start that still counts as one continuous flight.</summary>
        internal const double MaxSeamGapSeconds = 0.01;

        internal static GhostSeamRefusal DecidePair(GhostSeamPairFacts f)
        {
            if (!f.hasDirectPredecessor) return GhostSeamRefusal.NoDirectPredecessor;
            if (!f.primaryBranch) return GhostSeamRefusal.SideBranch;
            if (f.reFlyFork) return GhostSeamRefusal.ReFlyFork;
            if (!f.sameLaunch) return GhostSeamRefusal.OtherVessel;
            if (f.evaKerbal) return GhostSeamRefusal.EvaKerbal;
            if (f.seatDismount) return GhostSeamRefusal.SeatDismount;
            if (f.predecessorHasEnding) return GhostSeamRefusal.PredecessorHasEnding;
            if (f.looped) return GhostSeamRefusal.Looped;
            if (!f.sameParentAnchor) return GhostSeamRefusal.ParentAnchorDiffers;
            if (double.IsNaN(f.gapSeconds) || f.gapSeconds > MaxSeamGapSeconds) return GhostSeamRefusal.TimeGap;
            if (f.gapSeconds < -MaxSeamGapSeconds) return GhostSeamRefusal.TimeOverlap;
            if (!f.bothHaveStartSnapshots) return GhostSeamRefusal.NoStartSnapshot;
            if (f.newJointTurns) return GhostSeamRefusal.JointTurnsDiffer;
            if (!f.snapshotsEqual) return GhostSeamRefusal.SnapshotDiffers;
            return GhostSeamRefusal.None;
        }

        internal static GhostSeamRefusal DecideLive(GhostSeamLiveFacts f)
        {
            if (!f.predecessorBuilt) return GhostSeamRefusal.PredecessorNotBuilt;
            if (!f.predecessorEnded) return GhostSeamRefusal.PredecessorStillPlaying;
            if (!f.predecessorSnapshotCurrent) return GhostSeamRefusal.PredecessorSnapshotReplaced;
            if (f.predecessorIsLoopCopy) return GhostSeamRefusal.PredecessorIsLoopCopy;
            if (f.predecessorExploded) return GhostSeamRefusal.PredecessorExploded;
            if (f.predecessorSimplified) return GhostSeamRefusal.PredecessorSimplified;
            if (f.successorHeldHidden) return GhostSeamRefusal.ActivationHold;
            return GhostSeamRefusal.None;
        }

        /// <summary>The reason token of the seam log line.</summary>
        internal static string Token(GhostSeamRefusal refusal)
        {
            switch (refusal)
            {
                case GhostSeamRefusal.None: return "none";
                case GhostSeamRefusal.NoResolver: return "no-resolver";
                case GhostSeamRefusal.NoDirectPredecessor: return "no-direct-predecessor";
                case GhostSeamRefusal.SideBranch: return "side-branch";
                case GhostSeamRefusal.ReFlyFork: return "refly-fork";
                case GhostSeamRefusal.OtherVessel: return "other-vessel";
                case GhostSeamRefusal.EvaKerbal: return "eva-kerbal";
                case GhostSeamRefusal.SeatDismount: return "seat-dismount";
                case GhostSeamRefusal.PredecessorHasEnding: return "predecessor-has-ending";
                case GhostSeamRefusal.Looped: return "looped";
                case GhostSeamRefusal.ParentAnchorDiffers: return "parent-anchor-differs";
                case GhostSeamRefusal.TimeGap: return "time-gap";
                case GhostSeamRefusal.TimeOverlap: return "time-overlap";
                case GhostSeamRefusal.NoStartSnapshot: return "no-start-snapshot";
                case GhostSeamRefusal.SnapshotDiffers: return "snapshot-differs";
                case GhostSeamRefusal.JointTurnsDiffer: return "joint-turns-differ";
                case GhostSeamRefusal.PredecessorNotBuilt: return "predecessor-not-built";
                case GhostSeamRefusal.PredecessorStillPlaying: return "predecessor-still-playing";
                case GhostSeamRefusal.PredecessorSnapshotReplaced: return "predecessor-snapshot-replaced";
                case GhostSeamRefusal.PredecessorIsLoopCopy: return "predecessor-is-loop-copy";
                case GhostSeamRefusal.PredecessorExploded: return "predecessor-exploded";
                case GhostSeamRefusal.PredecessorSimplified: return "predecessor-simplified";
                case GhostSeamRefusal.ActivationHold: return "activation-hold";
                case GhostSeamRefusal.TransferFailed: return "transfer-failed";
                default: return "unknown";
            }
        }
    }

    /// <summary>
    /// The snapshot comparison of each pair of chain pieces, made once ahead of the seam. An
    /// answer is valid for the two nodes it was made from and for the committed list as it stood
    /// (<c>RecordingStore.StateVersion</c>): a replaced snapshot is another node, and any change of
    /// the list drops every answer.
    /// </summary>
    internal sealed class GhostSeamSnapshotMemo
    {
        private struct Entry
        {
            public ConfigNode predecessor;
            public ConfigNode successor;
            public bool equal;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private int listVersion = int.MinValue;

        /// <summary>Drops every answer when the committed list changed since the last call;
        /// true when it did.</summary>
        internal bool SyncToListVersion(int version)
        {
            if (version == listVersion) return false;
            listVersion = version;
            entries.Clear();
            return true;
        }

        internal bool TryGet(string successorId, ConfigNode predecessor, ConfigNode successor, out bool equal)
        {
            equal = false;
            if (successorId == null || !entries.TryGetValue(successorId, out Entry e)
                || !ReferenceEquals(e.predecessor, predecessor) || !ReferenceEquals(e.successor, successor))
                return false;
            equal = e.equal;
            return true;
        }

        /// <summary>The answer for a pair, compared now when there is no valid one.</summary>
        internal bool Resolve(string successorId, ConfigNode predecessor, ConfigNode successor,
            Func<ConfigNode, ConfigNode, bool> compare, out bool comparedNow)
        {
            comparedNow = false;
            if (predecessor == null || successor == null) return false;
            if (TryGet(successorId, predecessor, successor, out bool known)) return known;
            comparedNow = true;
            bool equal = ReferenceEquals(predecessor, successor) || compare(predecessor, successor);
            if (successorId != null)
                entries[successorId] = new Entry { predecessor = predecessor, successor = successor, equal = equal };
            return equal;
        }
    }
}
