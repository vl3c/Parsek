using System;
using System.Collections.Generic;

namespace Parsek
{
    // The recordings half of a seam hand-over (GhostSeamHandover): which two pieces of one flight
    // may share a ghost, with their snapshots compared ahead of the seam.
    internal sealed partial class ParsekFlightPlaybackHost
    {
        // Rows looked at in one frame while the comparisons are made; at most one comparison a frame.
        private const int SeamPairScanPerFrame = 16;

        private readonly GhostSeamSnapshotMemo seamSnapshotMemo = new GhostSeamSnapshotMemo();
        private IReadOnlyList<Recording> seamCommitted;
        private int seamScanCursor;
        private int seamPairsCompared;
        private int seamPairsEqual;

        /// <summary>
        /// Once a frame before the engine runs: compares the snapshots of at most one pair of chain
        /// pieces, so the answer waits at the seam. A changed committed list starts over.
        /// </summary>
        internal void CompareSeamSnapshotsAhead(IReadOnlyList<Recording> committed, int listVersion)
        {
            seamCommitted = committed;
            if (seamSnapshotMemo.SyncToListVersion(listVersion))
            {
                seamScanCursor = 0;
                seamPairsCompared = 0;
                seamPairsEqual = 0;
            }
            if (seamScanCursor >= committed.Count) return;
            int end = Math.Min(committed.Count, seamScanCursor + SeamPairScanPerFrame);
            while (seamScanCursor < end)
            {
                Recording successor = committed[seamScanCursor++];
                if (!TryReadSeamPairFacts(committed, successor, out Recording predecessor, out int _,
                        out GhostSeamPairFacts facts))
                    continue;
                // Only a pair nothing else refuses is worth a comparison.
                facts.snapshotsEqual = true;
                if (GhostSeamHandover.DecidePair(facts) != GhostSeamRefusal.None) continue;
                bool equal = seamSnapshotMemo.Resolve(successor.RecordingId, predecessor.GhostVisualSnapshot,
                    successor.GhostVisualSnapshot, RecordingSidecarStore.ConfigNodesEquivalent, out bool comparedNow);
                if (!comparedNow) continue;
                seamPairsCompared++;
                if (equal) seamPairsEqual++;
                break;
            }
            if (seamScanCursor >= committed.Count && seamPairsCompared > 0)
                ParsekLog.Verbose("Engine",
                    $"Chain seam snapshots compared ahead: pairs={seamPairsCompared} equal={seamPairsEqual} " +
                    $"recordings={committed.Count}");
        }

        /// <summary>The engine's question at a chain-seam spawn. A pair the pass above has not
        /// reached, or whose snapshot was replaced since, is compared here.</summary>
        internal GhostSeamPair ResolveSeamHandoverPair(int successorIndex)
        {
            IReadOnlyList<Recording> committed = seamCommitted;
            if (committed == null || successorIndex < 0 || successorIndex >= committed.Count)
                return GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            Recording successor = committed[successorIndex];
            if (!TryReadSeamPairFacts(committed, successor, out Recording predecessor, out int predecessorIndex,
                    out GhostSeamPairFacts facts))
                return GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            facts.snapshotsEqual = true;
            GhostSeamRefusal refusal = GhostSeamHandover.DecidePair(facts);
            if (refusal == GhostSeamRefusal.None)
            {
                facts.snapshotsEqual = seamSnapshotMemo.Resolve(successor.RecordingId, predecessor.GhostVisualSnapshot,
                    successor.GhostVisualSnapshot, RecordingSidecarStore.ConfigNodesEquivalent, out bool _);
                refusal = GhostSeamHandover.DecidePair(facts);
            }
            return new GhostSeamPair
            {
                predecessorIndex = predecessorIndex,
                refusal = refusal,
                predecessorSnapshot = predecessor.GhostVisualSnapshot,
            };
        }

        private static bool TryReadSeamPairFacts(
            IReadOnlyList<Recording> committed, Recording successor,
            out Recording predecessor, out int predecessorIndex, out GhostSeamPairFacts facts)
        {
            predecessor = null;
            facts = default(GhostSeamPairFacts);
            predecessorIndex = -1;
            // The cheap reads first: this runs over the whole list while the pass ahead fills.
            if (successor == null || string.IsNullOrEmpty(successor.ChainId)
                || successor.ChainBranch != 0 || successor.ChainIndex <= 0)
                return false;
            predecessorIndex = RecordingChainQueries.GetChainPredecessorIndex(successor);
            if (predecessorIndex < 0 || predecessorIndex >= committed.Count) return false;
            predecessor = committed[predecessorIndex];
            if (predecessor == null) return false;
            facts = ReadSeamPairFacts(predecessor, successor);
            return true;
        }

        /// <summary>What the two recordings say of the seam between them, the snapshot comparison
        /// left out (it is the one read that is not cheap).</summary>
        internal static GhostSeamPairFacts ReadSeamPairFacts(Recording predecessor, Recording successor)
        {
            return new GhostSeamPairFacts
            {
                hasDirectPredecessor = true,
                primaryBranch = predecessor.ChainBranch == 0 && successor.ChainBranch == 0,
                reFlyFork = !string.Equals(predecessor.CreatingSessionId ?? string.Empty,
                    successor.CreatingSessionId ?? string.Empty, StringComparison.Ordinal),
                sameLaunch = VesselLaunchIdentity.RecordingsShareLaunch(predecessor, successor),
                evaKerbal = !string.IsNullOrEmpty(predecessor.EvaCrewName) || !string.IsNullOrEmpty(successor.EvaCrewName),
                seatDismount = GhostPlaybackLogic.FindKerbalDecoupledAtRecordingEnd(predecessor) != 0u,
                predecessorHasEnding = predecessor.TerminalStateValue.HasValue,
                looped = predecessor.LoopPlayback || successor.LoopPlayback,
                sameParentAnchor = string.Equals(predecessor.ParentAnchorRecordingId ?? string.Empty,
                    successor.ParentAnchorRecordingId ?? string.Empty, StringComparison.Ordinal),
                gapSeconds = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(successor) - predecessor.EndUT,
                bothHaveStartSnapshots = predecessor.GhostVisualSnapshot != null && successor.GhostVisualSnapshot != null,
                newJointTurns = !JointTurn.CoveredBy(predecessor.PartEvents, successor.PartEvents),
            };
        }
    }
}
