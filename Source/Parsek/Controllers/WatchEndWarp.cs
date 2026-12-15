using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What happens to the warp rate when a watch's pending warp step runs (design-far-watch.md 8.4).</summary>
    internal enum WatchEndWarpAction
    {
        /// <summary>The watch goes on (the far watch handed back to a near watch on the ghost): the rate carries.</summary>
        Carry,
        /// <summary>The watch ended and the camera is back on the player's ship: time warp goes to 1x.</summary>
        ResetTo1x,
        /// <summary>The watch ended by a switch to another vessel (a Switch To): left to that switch.</summary>
        Leave,
    }

    /// <summary>
    /// The watch-end warp rule (owner ruling 2026-12-01, V: "at the end of the watch, when the
    /// camera goes back to the original vessel anchor, exit time warp (go to 1x) no matter what
    /// the warp speed was during the ghost watch"; 11:25Z, every watch end lands at 1x; 11:29Z,
    /// a ghost that becomes a real vessel ends the watch on the original vessel too). A near or
    /// far watch that ends with the camera back on the player's own ship (or, as the end
    /// spawn's fallback, on the spawned vessel) sets time warp to 1x (rails index 0, stock's
    /// rails mode) once that vessel holds focus; a watch that goes on (a near -> far
    /// takeover, a far -> near hand-back that stays on the ghost, a transfer between ghosts,
    /// segments or loop copies) keeps its rate, and a watch that ends by a Switch To another
    /// vessel leaves the rate to that switch. Pure: no game reads.
    /// </summary>
    internal static class WatchEndWarp
    {
        internal const string Tag = "WatchWarp";

        // Near-watch end reasons (the camera returns to the ship).
        internal const string ReasonWatchExit = "watch-exit";
        internal const string ReasonPlayerStop = "player-stop";
        internal const string ReasonDistanceCutoff = "distance-cutoff";
        internal const string ReasonEndHoldExpired = "end-hold-expired";
        internal const string ReasonGhostEnded = "ghost-ended";
        internal const string ReasonGhostGone = "ghost-gone";
        internal const string ReasonTargetLost = "target-lost";
        internal const string ReasonHeldGhostReleased = "held-ghost-released";
        internal const string ReasonGhostRetired = "ghost-retired";
        internal const string ReasonLoopUnitLeft = "loop-unit-left";
        internal const string ReasonReFlySuppressed = "refly-suppressed";
        /// <summary>The old watch ended for a switch to another ghost and the new one did not start.</summary>
        internal const string ReasonSwitchFailed = "switch-failed";
        /// <summary>
        /// The near watch ends because its ghost became a real vessel (the far watch's end reason
        /// is <see cref="FarWatchEndReason.GhostSpawned"/>): the camera stays on the player's
        /// vessel (owner ruling 2026-12-01 11:29Z). Its own reason so the warp choice for it is
        /// one switch: <see cref="EndSpawnSwitchResetsWarp"/>.
        /// </summary>
        internal const string ReasonGhostSpawned = "ghost-spawned";

        /// <summary>
        /// The near watch's end-spawn fallback: the player's vessel was gone, so focus went to the
        /// spawned vessel; its 1x waits for any focus (<see cref="IsEndSpawnReason"/>).
        /// </summary>
        internal const string ReasonGhostSpawnedFallback = "ghost-spawned-fallback";

        /// <summary>
        /// Whether a watch that ends for its ghost's spawn also sets 1x (owner ruling 2026-12-01
        /// 11:25Z); the one switch lives on <see cref="FarWatchWarpCarry.EndSpawnSwitchResetsWarp"/>.
        /// </summary>
        internal const bool EndSpawnSwitchResetsWarp = FarWatchWarpCarry.EndSpawnSwitchResetsWarp;

        // Near-watch exits that are not a watch end with the camera on the ship: the rate is kept.
        internal const string KeepSceneExit = "keep:scene-exit";
        internal const string KeepFastForwardTransfer = "keep:fast-forward-transfer";
        internal const string KeepFarWatchStart = "keep:far-watch-start";

        // Why a scheduled reset did not run.
        internal const string LeftSupersededByWatch = "superseded-by-new-watch";
        internal const string LeftShipNotActive = "ship-not-active";

        /// <summary>True for a near-watch exit reason that keeps the rate (not a watch end on the ship).</summary>
        internal static bool IsKeepReason(string endReason)
        {
            return endReason != null && endReason.StartsWith("keep:", StringComparison.Ordinal);
        }

        /// <summary>The reason token a near-watch exit logs; an unnamed exit is a plain watch exit.</summary>
        internal static string NearReasonToken(string endReason)
        {
            return string.IsNullOrEmpty(endReason) ? ReasonWatchExit : endReason;
        }

        /// <summary>
        /// True for the end spawn's fallback switch to the spawned vessel, near
        /// (<see cref="ReasonGhostSpawnedFallback"/>) or far (<see cref="FarWatchEndReason.EndSpawnSwitch"/>'s
        /// name): the camera goes to the spawned vessel, so the 1x waits for that vessel (any
        /// vessel but the drone) to hold focus instead of the player's ship.
        /// </summary>
        internal static bool IsEndSpawnReason(string reason)
        {
            return reason == ReasonGhostSpawnedFallback || reason == FarWatchEndReason.EndSpawnSwitch.ToString();
        }

        /// <summary>
        /// Whether a near-watch exit schedules the 1x reset: the camera went back to the active
        /// vessel (not skipped: a switch between ghosts or segments, the drone holding focus, the
        /// active vessel dying), the watch is not moving to another ghost, no camera drone exists
        /// (a far watch's end owns its own warp step) and the caller did not name a keep reason
        /// (a scene exit, a fast-forward transfer, a direct far start). The end for the ghost's
        /// spawn follows <see cref="EndSpawnSwitchResetsWarp"/>.
        /// </summary>
        internal static bool NearExitResetsWarp(bool cameraRestoredToShip, bool switchingWatch, bool droneExists,
            string endReason)
        {
            if (!cameraRestoredToShip || switchingWatch || droneExists)
                return false;
            if (endReason == ReasonGhostSpawned)
                return EndSpawnSwitchResetsWarp;
            return !IsKeepReason(endReason);
        }

        /// <summary>
        /// What a far watch's hand-back does with the warp (decided at the hand-back, before its
        /// 1x drop): a ghost that came near or a W on a near ghost resumes the near watch on the
        /// ghost (the watch goes on: carry); a Switch To another vessel leaves the rate to that
        /// switch; the end for the ghost's spawn (the return to the ship, or the fallback switch to
        /// the spawned vessel) follows <see cref="EndSpawnSwitchResetsWarp"/> (1x);
        /// every other end returns the camera to the ship (a stop, a watch exit, a ghost gone, a
        /// forced return, an alarm Jump to the ship, a loss): 1x.
        /// </summary>
        internal static WatchEndWarpAction HandBackAction(FarWatchEndReason reason, bool switchToOtherVessel)
        {
            switch (reason)
            {
                case FarWatchEndReason.GhostNearShip:
                case FarWatchEndReason.WatchNearGhost:
                    return WatchEndWarpAction.Carry;
                case FarWatchEndReason.EndSpawnSwitch:
                case FarWatchEndReason.GhostSpawned:
                    return EndSpawnSwitchResetsWarp ? WatchEndWarpAction.ResetTo1x : WatchEndWarpAction.Leave;
                case FarWatchEndReason.SwitchRequested:
                    return switchToOtherVessel ? WatchEndWarpAction.Leave : WatchEndWarpAction.ResetTo1x;
                default:
                    return WatchEndWarpAction.ResetTo1x;
            }
        }

        /// <summary>
        /// The action at the moment the pending step runs (the far watch idle, the ship settled,
        /// no lock or the lock wait used up). A carry whose watch did not go on (the near watch
        /// did not resume, or an aborted start's near watch ended) is a watch end on the ship: 1x.
        /// A reset a new watch already replaced stands aside, and so does one whose ship does not
        /// hold focus (the camera is not back on it). A lock wait that ran out does not stop the
        /// reset: 1x is never above a limit, and the player is never left above 1x.
        /// </summary>
        internal static WatchEndWarpAction ResolveAtGo(WatchEndWarpAction scheduled, bool watchRunning,
            string refusal, out string leftBecause)
        {
            leftBecause = null;
            if (scheduled == WatchEndWarpAction.Leave)
                return WatchEndWarpAction.Leave;
            if (scheduled == WatchEndWarpAction.Carry && watchRunning)
                return WatchEndWarpAction.Carry;
            if (watchRunning)
            {
                leftBecause = LeftSupersededByWatch;
                return WatchEndWarpAction.Leave;
            }
            if (refusal == FarWatchWarpCarry.RefusalShipNotActive)
            {
                leftBecause = LeftShipNotActive;
                return WatchEndWarpAction.Leave;
            }
            return WatchEndWarpAction.ResetTo1x;
        }

        /// <summary>
        /// The one Info line per reset: <c>watch end: time warp set to 1x reason=&lt;r&gt;
        /// at=&lt;moment&gt; fromRate=&lt;x&gt; fromIndex=&lt;idx&gt; &lt;rails|physics&gt;
        /// beforeRate=&lt;x&gt; toRate=&lt;x&gt; toMode=&lt;rails|physics&gt; lockWaits=&lt;n&gt;</c>.
        /// fromRate is the rate during the watch (read at its end, before any drop); beforeRate is
        /// the live rate just before the write.
        /// </summary>
        internal static string FormatResetLine(string reason, FarWatchWarpCarryMoment at, FarWatchWarpSnapshot from,
            float beforeRate, float toRate, bool toPhysics, int lockWaits)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "watch end: time warp set to 1x reason={0} at={1} fromRate={2} fromIndex={3} {4} beforeRate={5} toRate={6} toMode={7} lockWaits={8}",
                reason ?? ReasonWatchExit, FarWatchWarpCarry.MomentToken(at), from.Rate.ToString("0.##", ic),
                from.RateIndex.ToString(ic), FarWatchWarpCarry.ModeToken(from.Physics), beforeRate.ToString("0.##", ic),
                toRate.ToString("0.##", ic), FarWatchWarpCarry.ModeToken(toPhysics), lockWaits.ToString(ic));
        }

        /// <summary>A reset that stood aside: <c>watch end: time warp left reason=&lt;r&gt; at=&lt;m&gt; because=&lt;why&gt; fromRate=&lt;x&gt;</c>.</summary>
        internal static string FormatLeftLine(string reason, FarWatchWarpCarryMoment at, FarWatchWarpSnapshot from,
            string because)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end: time warp left reason={0} at={1} because={2} fromRate={3}",
                reason ?? ReasonWatchExit, FarWatchWarpCarry.MomentToken(at), because ?? "none",
                from.Rate.ToString("0.##", ic));
        }

        /// <summary>The wait line, rate-limited per wait reason: <c>watch end: time warp reset waiting for=&lt;w&gt; at=&lt;m&gt; reason=&lt;r&gt; lockWaits=&lt;n&gt;</c>.</summary>
        internal static string FormatWaitLine(FarWatchHandbackWarpStep step, FarWatchWarpCarryMoment at, string reason,
            int lockWaits)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end: time warp reset waiting for={0} at={1} reason={2} lockWaits={3}",
                FarWatchWarpCarry.StepToken(step), FarWatchWarpCarry.MomentToken(at), reason ?? ReasonWatchExit,
                lockWaits.ToString(ic));
        }
    }
}
