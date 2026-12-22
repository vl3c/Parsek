using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal partial class WatchModeController
    {
        /// <summary>
        /// W during a far watch on a plain overlap loop of one recording (design-far-watch.md
        /// 13 #30, owner ruling 2026-11-28): a copy of the watched recording launched after the
        /// watched copy joins the W list. The newest such copy comes first; its range is read
        /// from the ship and the W buttons' decision routes it (a hand-back and the near watch on
        /// it when it is near the ship, a follow switch when it is far). False when W walks
        /// today's list instead (no settled far follow, a mission unit, no newer copy, a copy
        /// not ready for the camera).
        /// </summary>
        private bool TryCycleToNewerOverlapCopyInFarWatch(IReadOnlyList<Recording> committed)
        {
            if (host == null || host.Engine == null)
                return false;
            int index = watchedRecordingIndex;
            if (committed == null || index < 0 || index >= committed.Count || committed[index] == null)
                return false;
            Recording rec = committed[index];
            bool following = host.IsFarWatchFollowingSettledForWatch;
            bool missionUnit = following && host.IsLoopUnitMemberForFarWatch(index);
            long watchedCycle = FarWatchOverlapCopyW.ResolveWatchedCycle(
                watchedOverlapCycleIndex, host.SlotLoopCycleForFarWatch(index));
            List<FarWatchLoopCopy> copies = following && !missionUnit ? CollectLoopCopiesForFarWatch(index) : null;
            bool found = FarWatchOverlapCopyW.TryPickNewerCopy(copies, watchedCycle,
                out FarWatchLoopCopy newer, out int liveCopies);
            FarWatchOverlapCopyStep step = FarWatchOverlapCopyW.DecideCandidate(following, missionUnit, watchedCycle, found);
            if (step != FarWatchOverlapCopyStep.Follow)
            {
                if (following)
                    ParsekLog.Verbose("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                        "W in far watch: no newer copy of the overlap loop rec=#{0} watchedCycle={1} liveCopies={2} step={3}",
                        index, watchedCycle, liveCopies, step));
                return false;
            }

            // The copy is built and placed before its range is read: far from the drone the
            // engine keeps a copy unloaded, and an unloaded copy has no position.
            if (!TryPrepareTransferCopy(index, rec, newer.Cycle, out GhostPlaybackState copy))
            {
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "W in far watch: newer copy of the overlap loop rec=#{0} cycle={1} not ready for the camera; W walks the list",
                    index, newer.Cycle));
                return false;
            }

            FarWatchWatchRequest routed = host.DecideFarWatchRequestForLoopCopy(
                index, out double distToShip, out bool onShipBody);
            step = FarWatchOverlapCopyW.MapRoutedDecision(routed, newer.IsSlot);
            ParsekLog.Info("CameraFollow", FarWatchOverlapCopyW.FormatStepLine(step, routed, index, rec.RecordingId,
                watchedCycle, newer.Cycle, liveCopies, distToShip, onShipBody));
            switch (step)
            {
                case FarWatchOverlapCopyStep.HandBack:
                    // The near watch after the hand-back enters on the slot's copy: this one.
                    host.ActOnFarWatchRequestForLoopCopy(routed, index, rec.RecordingId);
                    return true;
                case FarWatchOverlapCopyStep.Follow:
                    int moved = TryMoveWatchToMissionCopy(index, newer.Cycle, "far-w-newer-overlap-copy");
                    ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                        "W in far watch: followed the newer copy of the overlap loop rec=#{0} fromCycle={1} toCycle={2} moved={3}",
                        index, watchedCycle, newer.Cycle, moved != MissionCopyNotMoved));
                    return moved != MissionCopyNotMoved;
                default:
                    // A refusal takes the key: walking today's list would move the camera off
                    // the copy the player asked for.
                    return true;
            }
        }

        /// <summary>The live copies of one index: the slot's and every overlap copy, per cycle.</summary>
        private List<FarWatchLoopCopy> CollectLoopCopiesForFarWatch(int index)
        {
            var copies = new List<FarWatchLoopCopy>();
            if (host.Engine.TryGetGhostState(index, out GhostPlaybackState slot) && slot != null)
                copies.Add(new FarWatchLoopCopy(slot.loopCycleIndex, true, slot.isBoundaryOverlapSecondary,
                    slot.endedCopyHeld));
            if (host.Engine.TryGetOverlapGhosts(index, out List<GhostPlaybackState> overlaps) && overlaps != null)
            {
                for (int i = 0; i < overlaps.Count; i++)
                {
                    GhostPlaybackState o = overlaps[i];
                    if (o != null)
                        copies.Add(new FarWatchLoopCopy(o.loopCycleIndex, false, o.isBoundaryOverlapSecondary,
                            o.endedCopyHeld));
                }
            }
            return copies;
        }
    }
}
