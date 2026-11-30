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
        /// BeginHandoverBack, before its 1x drop: the far watch's rate and whether this end carries
        /// it (<see cref="FarWatchWarpCarry.HandBackRefusal"/>). It goes back after the teardown. An
        /// end before the takeover's carry ran carries the near watch's rate the takeover read.
        /// </summary>
        private void CaptureHandbackWarp()
        {
            bool fromTakeover;
            handbackWarp = FarWatchWarpCarry.HandBackFrom(takeoverWarpPending, takeoverWarp, ReadLiveWarpCore(),
                out fromTakeover);
            takeoverWarpPending = false;
            handbackWarpPending = handbackWarp.Valid;
            handbackWarpMoment = FarWatchWarpCarryMoment.HandBack;
            handbackWarpRefusal = FarWatchWarpCarry.HandBackRefusal(endReason);
            handbackWarpReturnUT = returnUT;
            handbackWarpShip = ship;
            handbackWarpLockWaits = 0;
            ParsekLog.Verbose(WarpTag, string.Format(ic,
                "far watch warp carry captured at=hand-back rateIndex={0} mode={1} endReason={2} refusal={3} source={4}",
                handbackWarp.RateIndex, FarWatchWarpCarry.ModeToken(handbackWarp.Physics), endReason,
                handbackWarpRefusal ?? "none", fromTakeover ? "takeover-snapshot" : "live"));
        }

        /// <summary>
        /// A start that aborted before the drone took focus (the ship never lost it): the near
        /// watch's rate goes back on the ship the same way as after a hand-back, once the
        /// takeover's retry had its chance to adopt it (<see cref="FarWatchWarpCarry.AbortRetryHoldSeconds"/>).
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
            handbackWarpReturnUT = double.NaN;
            handbackWarpShip = ship;
            handbackWarpLockWaits = 0;
            handbackWarpScheduledRealTime = Time.realtimeSinceStartup;
        }

        private void ClearHandbackWarpCarry()
        {
            handbackWarpPending = false;
            handbackWarpRefusal = null;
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
                IsActiveVesselCore(handbackWarpShip), ReadTimeWarpLockedCore(), handbackWarpLockWaits, out refusal);
            if (step != FarWatchHandbackWarpStep.Go)
            {
                if (step == FarWatchHandbackWarpStep.WaitLock)
                    handbackWarpLockWaits++;
                ParsekLog.VerboseRateLimited(WarpTag, "far-watch-warp-carry-wait-" + FarWatchWarpCarry.StepToken(step),
                    FarWatchWarpCarry.FormatWaitLine(step, handbackWarpMoment, handbackWarp, handbackWarpLockWaits), 5.0);
                return;
            }
            FarWatchWarpSnapshot from = handbackWarp;
            FarWatchWarpCarryMoment at = handbackWarpMoment;
            double ret = handbackWarpReturnUT;
            ClearHandbackWarpCarry();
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
