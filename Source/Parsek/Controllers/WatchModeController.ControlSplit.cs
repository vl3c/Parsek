using System;
using System.Globalization;

// [ERS-exempt] The watch keys on the watched slot's index in the raw committed list
// (as WatchModeController.cs), and the carrier is that list's index too.
namespace Parsek
{
    /// <summary>
    /// The watch follows control at a separation the watched recording flies on past (owner
    /// ruling 2026-12-19: when the watched vessel drops a piece with no controller, the camera
    /// stays on the vessel being watched). KSP keeps the original vessel on the side of the
    /// craft's root part, so the recording that goes on past the split can be the uncontrolled
    /// piece while the ship with every controller becomes the child
    /// (<see cref="GhostPlaybackLogic.FindControlCarrierAtContinuingSplit"/>). The follow runs in
    /// every watch, near or far, rewatch or not, like the Board and Dock follows
    /// (design-mission-rewatch.md 14.1 rules 6 and 9); a looped watch and a Profile jump's
    /// follow keep their own hand-overs.
    /// </summary>
    internal partial class WatchModeController
    {
        /// <summary>Real seconds the follow waits for the carrier's ghost before it gives up.</summary>
        internal const float ControlSplitCarrierWaitSeconds = 3f;

        // The watched recording the crossing window belongs to, and the playback UT it reached.
        private string controlSplitCheckedRecordingId;
        private double controlSplitCheckedUT = double.NaN;
        // Real time the follow first waited for a carrier's ghost (-1 = not waiting).
        private float controlSplitWaitSinceReal = -1f;

        /// <summary>Test seam: the hand-over to a committed index; true when it took (null = <see cref="TransferWatchToNextSegment"/>).</summary>
        internal Func<int, bool> ControlSplitTransferForTesting;

        /// <summary>
        /// Called each frame from <see cref="UpdateWatchCamera"/> after the end hold: when the
        /// clock crossed a split of the watched recording where control left it, hand the watch
        /// to the ship that took the controllers and make that ship the session's identity.
        /// True when the watch moved this frame.
        /// </summary>
        internal bool TryFollowControlAtContinuingSplit()
        {
            var committed = PlaybackRows.All;
            int idx = watchedRecordingIndex;
            if (idx < 0 || idx >= committed.Count || committed[idx] == null)
            {
                ResetControlSplitFollow(null, double.NaN);
                return false;
            }

            Recording rec = committed[idx];
            double nowUT = CurrentUTNow();
            if (!string.Equals(controlSplitCheckedRecordingId, rec.RecordingId, StringComparison.Ordinal)
                || double.IsNaN(controlSplitCheckedUT) || nowUT < controlSplitCheckedUT)
            {
                // A new watched recording, or the clock went back: nothing behind the clock is asked.
                ResetControlSplitFollow(rec.RecordingId, nowUT);
                return false;
            }
            if (!(nowUT > controlSplitCheckedUT))
                return false;

            string standDown = ControlSplitStandDownReason(rec, idx, nowUT);
            if (standDown != null)
            {
                ParsekLog.VerboseRateLimited("CameraFollow", "control-split-stand-down-" + standDown,
                    "Control split follow stands down for #" + idx.ToString(CultureInfo.InvariantCulture)
                        + " (" + rec.RecordingId + "): " + standDown, 5.0);
                ResetControlSplitFollow(rec.RecordingId, nowUT);
                return false;
            }

            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            GhostPlaybackLogic.WatchControlSplitDecision d = GhostPlaybackLogic.FindControlCarrierAtContinuingSplit(
                rec, controlSplitCheckedUT, nowUT, committed, RecordingStore.CommittedTrees,
                HasActiveGhost, supersedes);

            if (d.IsMove && FollowControlTo(idx, rec, d, nowUT))
                return true;

            if (d.IsMove || d.IsPending)
            {
                // The carrier's ghost is not built yet (or not ready for the camera): wait, keeping
                // the window open, for at most ControlSplitCarrierWaitSeconds of real time.
                float nowReal = RealtimeNow();
                if (controlSplitWaitSinceReal < 0f)
                {
                    controlSplitWaitSinceReal = nowReal;
                    ParsekLog.Verbose("CameraFollow",
                        "Control left the watched vessel at split " + FormatControlSplit(idx, d)
                            + ": waiting for the carrier's ghost");
                }
                if (nowReal - controlSplitWaitSinceReal < ControlSplitCarrierWaitSeconds)
                    return false;
                ParsekLog.Info("CameraFollow",
                    "Control split follow gave up at split " + FormatControlSplit(idx, d)
                        + ": the carrier's ghost was not ready within "
                        + ControlSplitCarrierWaitSeconds.ToString("0.#", CultureInfo.InvariantCulture)
                        + " s, the watch stays on #" + idx.ToString(CultureInfo.InvariantCulture));
                ResetControlSplitFollow(rec.RecordingId, nowUT);
                return false;
            }

            if (!string.Equals(d.Reason, GhostPlaybackLogic.ControlSplitNoneCrossed, StringComparison.Ordinal))
            {
                ParsekLog.VerboseRateLimited("CameraFollow",
                    "control-split-stay-" + (d.BranchPointId ?? "?") + "-" + d.Reason,
                    "Control split: the watch stays on #" + idx.ToString(CultureInfo.InvariantCulture)
                        + " (" + rec.RecordingId + ") at split bp=" + (d.BranchPointId ?? "?")
                        + " ut=" + d.BranchPointUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " reason=" + d.Reason, 5.0);
            }
            ResetControlSplitFollow(rec.RecordingId, nowUT);
            return false;
        }

        private bool FollowControlTo(int fromIdx, Recording fromRec, GhostPlaybackLogic.WatchControlSplitDecision d, double nowUT)
        {
            int target = d.TargetIndex;
            bool moved = ControlSplitTransferForTesting != null
                ? ControlSplitTransferForTesting(target)
                : TransferWatchToNextSegment(target);
            if (!moved)
                return false;

            ParsekLog.Info("CameraFollow",
                "Control left the watched vessel at split " + FormatControlSplit(fromIdx, d)
                    + " to=#" + target.ToString(CultureInfo.InvariantCulture)
                    + " id=" + PlaybackRows.All[target].RecordingId
                    + " identity=" + (d.CarrierGuid ?? "unknown")
                    + " (was " + (watchedIdentityGuid ?? "unknown") + ")");
            // The transfer keeps the session's identity, which is the uncontrolled piece's guid:
            // the ship the watch follows from here on is the carrier.
            watchedIdentityGuid = d.CarrierGuid;
            ResetControlSplitFollow(
                watchedRecordingIndex >= 0 && watchedRecordingIndex < PlaybackRows.All.Count
                    ? PlaybackRows.All[watchedRecordingIndex].RecordingId
                    : null,
                nowUT);
            return true;
        }

        /// <summary>
        /// The watches this follow leaves to their own hand-overs: a looped recording or a loop
        /// unit member (the unit's branch continuation), and a Profile jump's follow, which moves
        /// the watch along the row's own separation lineage (design-mission-rewatch.md 13.9).
        /// </summary>
        private string ControlSplitStandDownReason(Recording rec, int idx, double nowUT)
        {
            // host is never null (the constructor refuses one); Unity's == would read a
            // headless host as destroyed.
            if (host.ShouldLoopPlaybackForWatch(rec))
                return "looped";
            // A further ship is always a loop unit's, also while it waits between two runs.
            if (rec.ShipRowOf != null)
                return "loop-unit-member";
            if (host.Engine != null
                && host.TryResolveUnitMemberPlaybackUTForWatch(idx, nowUT, rec.StartUT, rec.EndUT, out _))
                return "loop-unit-member";
            if (RewatchHooks.CallIsJumpFollowActive())
                return "jump-follow";
            return null;
        }

        private void ResetControlSplitFollow(string recordingId, double ut)
        {
            controlSplitCheckedRecordingId = recordingId;
            controlSplitCheckedUT = ut;
            controlSplitWaitSinceReal = -1f;
        }

        private static string FormatControlSplit(int fromIdx, GhostPlaybackLogic.WatchControlSplitDecision d)
        {
            var ic = CultureInfo.InvariantCulture;
            return "bp=" + (d.BranchPointId ?? "?")
                + " ut=" + d.BranchPointUT.ToString("F2", ic)
                + " from=#" + fromIdx.ToString(ic)
                + " carrier=#" + d.CarrierIndex.ToString(ic)
                + " carried=" + (d.Carried ?? "none");
        }
    }
}
