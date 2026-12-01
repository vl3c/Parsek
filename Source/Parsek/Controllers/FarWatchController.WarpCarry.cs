using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far watch's warp carry (design-far-watch.md 8.4): the takeover and the hand-back run
    /// their switch at 1x (<c>TimeWarp.SetRate(0)</c> in <see cref="TryStart"/> and
    /// <see cref="BeginHandoverBack"/>); the rate the player had is read before that drop and put
    /// back once the new vessel holds focus. The decision is <see cref="FarWatchWarpCarry"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // The near watch's rate, read in TryStart before the 1x drop; put back at Following.
        private FarWatchWarpSnapshot takeoverWarp;
        private bool takeoverWarpPending;

        // The far watch's rate, read in BeginHandoverBack (or the near watch's after an abort
        // before the drone took focus); put back once the watch is idle and the ship has settled.
        private FarWatchWarpSnapshot handbackWarp;
        private bool handbackWarpPending;
        private FarWatchWarpCarryMoment handbackWarpMoment;
        private string handbackWarpRefusal;
        // What the pending step does (WatchEndWarp, owner ruling 2026-12-01): carry the rate on a
        // watch that goes on, 1x on a watch that ended on the ship, nothing on a switch elsewhere.
        private WatchEndWarpAction handbackWarpAction;
        private string handbackWarpEndReason;
        // The end spawn's fallback switch: the camera goes to the spawned vessel, so the 1x waits for any
        // focus but the drone's (the step runs only once the far watch is idle) instead of the ship.
        private bool handbackWarpAnyFocus;
        private double handbackWarpReturnUT = double.NaN;
        private Vessel handbackWarpShip;
        private int handbackWarpLockWaits;
        // Real time an aborted start's carry was scheduled (FarWatchWarpCarry.AbortRetryHoldSeconds).
        private float handbackWarpScheduledRealTime;

        /// <summary>The live rate as a snapshot, or an invalid one with no TimeWarp.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FarWatchWarpSnapshot ReadLiveWarpCore()
        {
            try
            {
                TimeWarp tw = TimeWarp.fetch;
                if (tw == null)
                    return default(FarWatchWarpSnapshot);
                return FarWatchWarpCarry.Capture(tw.current_rate_index, tw.Mode == TimeWarp.Modes.LOW,
                    tw.warpRates, tw.physicsWarpRates);
            }
            catch (Exception)
            {
                return default(FarWatchWarpSnapshot);
            }
        }

        /// <summary>
        /// TryStart, before its 1x drop: the near watch's rate is kept for the takeover. A hand-back
        /// carry still waiting (a new watch right after a hand-back) hands its rate to this watch
        /// when the live rate is still the hand-back's 1x. An aborted start's carry waiting for this
        /// retry is adopted the same way, logged rate-limited: a drone that keeps failing to load
        /// retries every few seconds, and the one Info line is the carry that finally runs.
        /// </summary>
        private void CaptureTakeoverWarp()
        {
            FarWatchWarpSnapshot live = ReadLiveWarpCore();
            if (handbackWarpPending && handbackWarpAction == WatchEndWarpAction.ResetTo1x)
            {
                // A new far watch starts before a watch end's 1x ran: the watch goes on, so the
                // live rate (still the ended watch's) carries into it and the reset stands aside.
                ParsekLog.Info(WatchEndWarp.Tag, WatchEndWarp.FormatLeftLine(handbackWarpEndReason, handbackWarpMoment,
                    handbackWarp, WatchEndWarp.LeftSupersededByWatch));
                ClearHandbackWarpCarry();
            }
            if (handbackWarpPending)
            {
                FarWatchWarpSnapshot carried = handbackWarp;
                bool adopt = FarWatchWarpCarry.AdoptsPendingCarry(live, carried);
                var plan = new FarWatchWarpCarryPlan
                {
                    Reason = FarWatchWarpCarry.ReasonRefused,
                    LimitedBy = FarWatchWarpCarry.LimitNone,
                    Refusal = FarWatchWarpCarry.RefusalNewWatch,
                };
                string line = FarWatchWarpCarry.FormatCarryLine(carried, live.RateIndex, live.Physics, live.Rate,
                    handbackWarpMoment, plan) + " adoptedByNewWatch=" + (adopt ? "True" : "False");
                if (handbackWarpMoment == FarWatchWarpCarryMoment.Abort)
                    ParsekLog.VerboseRateLimited(WarpTag, "far-watch-warp-carry-retry-adopted", line, 5.0);
                else
                    ParsekLog.Info(WarpTag, line);
                if (adopt)
                    live = carried;
                ClearHandbackWarpCarry();
            }
            takeoverWarp = live;
            takeoverWarpPending = live.Valid;
        }

        /// <summary>
        /// The takeover's carry, on the transition to Following (the drone holds focus and owns the
        /// warp): the near watch's rate goes back on its ladder under Parsek's return-point ceiling,
        /// the far watch's one limit (owner ruling 2026-11-29). A physics rate is set by writing
        /// stock's public <c>TimeWarp.Mode</c> (the patch refuses stock's own switch to LOW while
        /// the far watch owns the warp, and the rung is 0 here, where stock's switch would allow it).
        /// </summary>
        private void ApplyTakeoverWarpCarry()
        {
            if (!takeoverWarpPending)
                return;
            takeoverWarpPending = false;
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
            {
                LogCarryWithoutTimeWarp(takeoverWarp, FarWatchWarpCarryMoment.Takeover);
                return;
            }
            double now = Planetarium.GetUniversalTime();
            int ceiling = FarWatchWarpLimits.CeilingRateIndex(tw.warpRates, Time.fixedDeltaTime, now, returnUT);
            FarWatchWarpCarryPlan plan = FarWatchWarpCarry.Plan(takeoverWarp, tw.current_rate_index,
                tw.warpRates, tw.physicsWarpRates, ceiling, PhysicsWarpAllowedCore(), null);
            ApplyWarpCarryPlan(tw, takeoverWarp, plan, FarWatchWarpCarryMoment.Takeover, stockModeSwitch: false);
        }

        /// <summary>
        /// BeginHandoverBack, before its 1x drop: the far watch's rate and what this end does with
        /// it (<see cref="WatchEndWarp.HandBackAction"/>): carried after the teardown when the near
        /// watch resumes on the ghost, 1x when the camera goes back to the ship, left to a switch
        /// to another vessel. An end before the takeover's carry ran reads the near watch's rate
        /// the takeover read.
        /// </summary>
        private void CaptureHandbackWarp()
        {
            bool fromTakeover;
            handbackWarp = FarWatchWarpCarry.HandBackFrom(takeoverWarpPending, takeoverWarp, ReadLiveWarpCore(),
                out fromTakeover);
            takeoverWarpPending = false;
            handbackWarpPending = handbackWarp.Valid;
            handbackWarpMoment = FarWatchWarpCarryMoment.HandBack;
            bool switchToOtherVessel = pendingSwitchTarget != null;
            handbackWarpRefusal = FarWatchWarpCarry.HandBackRefusal(endReason, switchToOtherVessel);
            handbackWarpAction = WatchEndWarp.HandBackAction(endReason, switchToOtherVessel);
            handbackWarpEndReason = endReason.ToString();
            handbackWarpAnyFocus = WatchEndWarp.IsEndSpawnReason(handbackWarpEndReason);
            handbackWarpReturnUT = returnUT;
            handbackWarpShip = ship;
            handbackWarpLockWaits = 0;
            ParsekLog.Verbose(WarpTag, string.Format(ic,
                "far watch warp carry captured at=hand-back rateIndex={0} mode={1} endReason={2} refusal={3} source={4} action={5}",
                handbackWarp.RateIndex, FarWatchWarpCarry.ModeToken(handbackWarp.Physics), endReason,
                handbackWarpRefusal ?? "none", fromTakeover ? "takeover-snapshot" : "live", handbackWarpAction));
        }

        /// <summary>
        /// A start that aborted before the drone took focus (the ship never lost it): the near
        /// watch's rate goes back on the ship the same way as after a hand-back, once the
        /// takeover's retry had its chance to adopt it (<see cref="FarWatchWarpCarry.AbortRetryHoldSeconds"/>),
        /// while that near watch still runs; when it ended too, the watch ended on the ship: 1x
        /// (<see cref="WatchEndWarp.ResolveAtGo"/>).
        /// </summary>
        private void ScheduleAbortWarpCarry()
        {
            if (!takeoverWarpPending)
                return;
            takeoverWarpPending = false;
            handbackWarp = takeoverWarp;
            handbackWarpPending = takeoverWarp.Valid;
            handbackWarpMoment = FarWatchWarpCarryMoment.Abort;
            handbackWarpRefusal = null;
            handbackWarpAction = WatchEndWarpAction.Carry;
            handbackWarpEndReason = endReason.ToString();
            handbackWarpReturnUT = double.NaN;
            handbackWarpShip = ship;
            handbackWarpLockWaits = 0;
            handbackWarpScheduledRealTime = Time.realtimeSinceStartup;
        }

        /// <summary>
        /// A far watch lost after the drone took focus that hands focus back to the ship (7.6): it
        /// never ran the hand-back's 1x drop, so the far watch's rate would stay on the ship. The
        /// watch ended on the ship: 1x once it holds focus and has settled (owner ruling 2026-12-01).
        /// </summary>
        private void ScheduleLossWarpReset()
        {
            takeoverWarpPending = false;
            handbackWarp = ReadLiveWarpCore();
            handbackWarpPending = true;
            handbackWarpMoment = FarWatchWarpCarryMoment.Loss;
            handbackWarpRefusal = null;
            handbackWarpAction = WatchEndWarpAction.ResetTo1x;
            handbackWarpEndReason = endReason.ToString();
            handbackWarpReturnUT = double.NaN;
            handbackWarpShip = ship;
            handbackWarpLockWaits = 0;
            handbackWarpScheduledRealTime = ReadRealtimeCore();
        }

        /// <summary>
        /// A near watch ended with the camera back on the ship (<see cref="WatchEndWarp.NearExitResetsWarp"/>):
        /// time warp goes to 1x on the next idle Update, through the same guards as the hand-back's
        /// carry. A pending far-watch step is replaced: the watch it served has ended. The rate is
        /// read here, before anything drops it, for the log.
        /// </summary>
        internal void ScheduleNearWatchEndWarpReset(string reason)
        {
            if (handbackWarpPending)
                ParsekLog.Verbose(WatchEndWarp.Tag, string.Format(ic,
                    "watch end: a pending warp step at={0} action={1} is replaced by the near watch end",
                    FarWatchWarpCarry.MomentToken(handbackWarpMoment), handbackWarpAction));
            takeoverWarpPending = false;
            handbackWarp = ReadLiveWarpCore();
            handbackWarpPending = true;
            handbackWarpMoment = FarWatchWarpCarryMoment.NearExit;
            handbackWarpRefusal = null;
            handbackWarpAction = WatchEndWarpAction.ResetTo1x;
            handbackWarpEndReason = WatchEndWarp.NearReasonToken(reason);
            handbackWarpAnyFocus = WatchEndWarp.IsEndSpawnReason(handbackWarpEndReason);
            handbackWarpReturnUT = double.NaN;
            handbackWarpShip = ResolvePlayerShipCore();
            handbackWarpLockWaits = 0;
            handbackWarpScheduledRealTime = ReadRealtimeCore();
            ParsekLog.Verbose(WatchEndWarp.Tag, string.Format(ic,
                "watch end: near watch ended reason={0} rateIndex={1} {2}; time warp goes to 1x once the ship holds focus",
                handbackWarpEndReason, handbackWarp.RateIndex, FarWatchWarpCarry.ModeToken(handbackWarp.Physics)));
        }

        /// <summary>
        /// The end spawn's fallback moved focus from the ship to the spawned vessel: the pending
        /// 1x the hand-back decided waits for that vessel (any focus) and logs its reason.
        /// </summary>
        private void RetargetWarpStepToSpawned()
        {
            if (!handbackWarpPending)
                return;
            handbackWarpAnyFocus = true;
            handbackWarpEndReason = FarWatchEndReason.EndSpawnSwitch.ToString();
            handbackWarpAction = WatchEndWarp.HandBackAction(FarWatchEndReason.EndSpawnSwitch, false);
            handbackWarpRefusal = FarWatchWarpCarry.HandBackRefusal(FarWatchEndReason.EndSpawnSwitch, false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel ResolvePlayerShipCore()
        {
            try
            {
                return FarWatchPlayerVessel.Resolve();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore()
        {
            try
            {
                return Time.realtimeSinceStartup;
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        private void ClearHandbackWarpCarry()
        {
            handbackWarpPending = false;
            handbackWarpRefusal = null;
            handbackWarpAction = WatchEndWarpAction.Carry;
            handbackWarpEndReason = null;
            handbackWarpAnyFocus = false;
            handbackWarpShip = null;
            handbackWarpReturnUT = double.NaN;
            handbackWarpLockWaits = 0;
        }

        /// <summary>A scene exit or the test runner's reset: no carry (the next scene starts at stock's rate).</summary>
        private void DropWarpCarries(string why)
        {
            if (takeoverWarpPending || handbackWarpPending)
                ParsekLog.Verbose(WarpTag, "far watch warp carry dropped: " + (why ?? "(none)"));
            takeoverWarpPending = false;
            ClearHandbackWarpCarry();
        }

        /// <summary>
        /// One Update while idle: the hand-back's carry goes back once the ship holds focus, its
        /// settle check has read the unpacked ship (a landed ship; rails warp would pack it again
        /// first) and no TIMEWARP lock is set (<see cref="FarWatchWarpCarry.DecideHandbackStep"/>).
        /// The ship is the active vessel again and the far watch no longer owns the warp, so
        /// stock's own limits for the ship apply through stock's <c>SetRate</c>, and a physics rate
        /// goes through stock's own mode switch.
        /// </summary>
        private void TickHandbackWarpCarry()
        {
            if (!handbackWarpPending || IsRunning)
                return;
            string refusal;
            FarWatchHandbackWarpStep step = FarWatchWarpCarry.DecideHandbackStep(settleWatch.Armed, handbackWarpMoment,
                Time.realtimeSinceStartup - handbackWarpScheduledRealTime, handbackWarpRefusal,
                handbackWarpAnyFocus || IsActiveVesselCore(handbackWarpShip), ReadTimeWarpLockedCore(),
                handbackWarpLockWaits, out refusal);
            if (step != FarWatchHandbackWarpStep.Go)
            {
                if (step == FarWatchHandbackWarpStep.WaitLock)
                    handbackWarpLockWaits++;
                if (handbackWarpAction == WatchEndWarpAction.ResetTo1x)
                    ParsekLog.VerboseRateLimited(WatchEndWarp.Tag, "watch-end-warp-wait-" + FarWatchWarpCarry.StepToken(step),
                        WatchEndWarp.FormatWaitLine(step, handbackWarpMoment, handbackWarpEndReason, handbackWarpLockWaits), 5.0);
                else
                    ParsekLog.VerboseRateLimited(WarpTag, "far-watch-warp-carry-wait-" + FarWatchWarpCarry.StepToken(step),
                        FarWatchWarpCarry.FormatWaitLine(step, handbackWarpMoment, handbackWarp, handbackWarpLockWaits), 5.0);
                return;
            }
            FarWatchWarpSnapshot from = handbackWarp;
            FarWatchWarpCarryMoment at = handbackWarpMoment;
            double ret = handbackWarpReturnUT;
            string endWhy = handbackWarpEndReason;
            int lockWaits = handbackWarpLockWaits;
            string leftBecause;
            WatchEndWarpAction action = WatchEndWarp.ResolveAtGo(handbackWarpAction, host.IsWatchingGhost, refusal,
                out leftBecause);
            ClearHandbackWarpCarry();
            if (action == WatchEndWarpAction.ResetTo1x)
            {
                ApplyWatchEndReset(from, at, endWhy, lockWaits);
                return;
            }
            if (leftBecause != null)
            {
                ParsekLog.Info(WatchEndWarp.Tag, WatchEndWarp.FormatLeftLine(endWhy, at, from, leftBecause));
                return;
            }
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
            {
                LogCarryWithoutTimeWarp(from, at);
                return;
            }
            int ceiling = double.IsNaN(ret)
                ? -1
                : FarWatchWarpLimits.CeilingRateIndex(tw.warpRates, Time.fixedDeltaTime, Planetarium.GetUniversalTime(), ret);
            FarWatchWarpCarryPlan plan = FarWatchWarpCarry.Plan(from, tw.current_rate_index,
                tw.warpRates, tw.physicsWarpRates, ceiling, PhysicsWarpAllowedCore(), refusal);
            ApplyWarpCarryPlan(tw, from, plan, at, stockModeSwitch: true);
        }

        /// <summary>
        /// The watch-end 1x (owner ruling 2026-12-01): rails index 0 at once and stock's rails
        /// mode (physics warp off), whatever the rate was during the watch. The ship holds focus
        /// and the far watch no longer owns the warp, so this is stock's own SetRate / setMode.
        /// </summary>
        private void ApplyWatchEndReset(FarWatchWarpSnapshot from, FarWatchWarpCarryMoment at, string reason, int lockWaits)
        {
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
            {
                ParsekLog.Info(WatchEndWarp.Tag, WatchEndWarp.FormatLeftLine(reason, at, from, "no-timewarp"));
                return;
            }
            float beforeRate = FarWatchWarpCarry.Capture(tw.current_rate_index, tw.Mode == TimeWarp.Modes.LOW,
                tw.warpRates, tw.physicsWarpRates).Rate;
            try
            {
                TimeWarp.SetRate(0, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(WatchEndWarp.Tag, "watch end: time warp SetRate(0) threw " + ex.GetType().Name + ": " + ex.Message);
            }
            if (tw.Mode == TimeWarp.Modes.LOW && !InvokeStockSetMode(tw, TimeWarp.Modes.HIGH))
                ParsekLog.Warn(WatchEndWarp.Tag, "watch end: stock refused the rails mode; physics warp stays selected at 1x");
            bool toPhysics = tw.Mode == TimeWarp.Modes.LOW;
            float toRate = FarWatchWarpCarry.Capture(tw.current_rate_index, toPhysics, tw.warpRates, tw.physicsWarpRates).Rate;
            ParsekLog.Info(WatchEndWarp.Tag, WatchEndWarp.FormatResetLine(reason, at, from, beforeRate, toRate, toPhysics, lockWaits));
        }

        private void ApplyWarpCarryPlan(TimeWarp tw, FarWatchWarpSnapshot from, FarWatchWarpCarryPlan plan,
            FarWatchWarpCarryMoment at, bool stockModeSwitch)
        {
            if (plan.Apply)
            {
                if (!SetWarpModeForCarry(tw, plan.Physics, stockModeSwitch))
                {
                    plan.Apply = false;
                    plan.Reason = FarWatchWarpCarry.ReasonRefused;
                    plan.Refusal = FarWatchWarpCarry.RefusalModeSwitch;
                }
                else
                {
                    try
                    {
                        TimeWarp.SetRate(plan.RateIndex, false, false);
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(WarpTag, "far watch warp carry SetRate threw " + ex.GetType().Name + ": " + ex.Message);
                    }
                    if (tw.current_rate_index < plan.RateIndex && plan.LimitedBy == FarWatchWarpCarry.LimitNone)
                        plan.LimitedBy = FarWatchWarpCarry.LimitStock;
                }
            }
            bool toPhysics = tw.Mode == TimeWarp.Modes.LOW;
            int toIdx = tw.current_rate_index;
            float toRate = FarWatchWarpCarry.Capture(toIdx, toPhysics, tw.warpRates, tw.physicsWarpRates).Rate;
            ParsekLog.Info(WarpTag, FarWatchWarpCarry.FormatCarryLine(from, toIdx, toPhysics, toRate, at, plan));
        }

        private bool SetWarpModeForCarry(TimeWarp tw, bool physics, bool stockModeSwitch)
        {
            TimeWarp.Modes want = physics ? TimeWarp.Modes.LOW : TimeWarp.Modes.HIGH;
            if (tw.Mode == want)
                return true;
            if (physics && !stockModeSwitch)
            {
                try
                {
                    tw.Mode = TimeWarp.Modes.LOW;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(WarpTag, "far watch warp carry mode write threw " + ex.GetType().Name);
                }
                return tw.Mode == want;
            }
            return InvokeStockSetMode(tw, want);
        }

        private static void LogCarryWithoutTimeWarp(FarWatchWarpSnapshot from, FarWatchWarpCarryMoment at)
        {
            var plan = new FarWatchWarpCarryPlan
            {
                Reason = FarWatchWarpCarry.ReasonRefused,
                LimitedBy = FarWatchWarpCarry.LimitNone,
                Refusal = FarWatchWarpCarry.RefusalNoLadder,
            };
            ParsekLog.Info(WarpTag, FarWatchWarpCarry.FormatCarryLine(from, 0, false, 1f, at, plan));
        }

        /// <summary>Stock's own permission for physics warp, the gate its physics-warp key reads; true when unreadable.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PhysicsWarpAllowedCore()
        {
            try
            {
                Game game = HighLogic.CurrentGame;
                if (game == null || game.Parameters == null || game.Parameters.Flight == null)
                    return true;
                return game.Parameters.Flight.CanTimeWarpLow;
            }
            catch (Exception)
            {
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadTimeWarpLockedCore()
        {
            try
            {
                return InputLockManager.IsLocked(ControlTypes.TIMEWARP);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
