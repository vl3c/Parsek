using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where a far-watch warp carry runs (design-far-watch.md 8.4).</summary>
    internal enum FarWatchWarpCarryMoment
    {
        /// <summary>The near watch's rate, put back once the drone holds focus (Following).</summary>
        Takeover,
        /// <summary>The far watch's rate, put back once the ship holds focus and has settled.</summary>
        HandBack,
        /// <summary>A start that aborted before the drone took focus: the near watch's rate, put back on the ship.</summary>
        Abort,
        /// <summary>A near watch ended with the camera back on the ship: time warp goes to 1x (decided by WatchEndWarp).</summary>
        NearExit,
        /// <summary>A far watch lost after the drone took focus, ending on the ship: time warp goes to 1x.</summary>
        Loss,
    }

    /// <summary>The warp rate the player had: the rung, the ladder (rails or physics) and the rate on it.</summary>
    internal struct FarWatchWarpSnapshot
    {
        internal bool Valid;
        internal int RateIndex;
        /// <summary>True for stock's LOW mode (physics warp), false for HIGH (rails).</summary>
        internal bool Physics;
        /// <summary>The rate value at <see cref="RateIndex"/> on its ladder when it was read.</summary>
        internal float Rate;
    }

    /// <summary>What a carry sets: the rung and ladder, or nothing (the rate stays at 1x).</summary>
    internal struct FarWatchWarpCarryPlan
    {
        internal bool Apply;
        internal int RateIndex;
        internal bool Physics;
        /// <summary>carried | nothing-to-carry | refused | limited-to-1x</summary>
        internal string Reason;
        /// <summary>none | rate-table | ceiling:return, or stock (set after the apply when stock lowered it).</summary>
        internal string LimitedBy;
        /// <summary>The refusal token, or null.</summary>
        internal string Refusal;
    }

    /// <summary>What a pending hand-back carry does on one idle Update (design-far-watch.md 8.4).</summary>
    internal enum FarWatchHandbackWarpStep
    {
        /// <summary>The ship's settle check is still reading it (a landed ship: rails warp would pack it again first).</summary>
        WaitSettle,
        /// <summary>An aborted start's carry waits out the takeover's retry, which adopts it.</summary>
        WaitRetry,
        /// <summary>A TIMEWARP input lock is set: waited up to <see cref="FarWatchWarpCarry.LockWaitMaxUpdates"/>.</summary>
        WaitLock,
        /// <summary>Plan the carry now, with the refusal the decision hands back.</summary>
        Go,
    }

    /// <summary>
    /// The far watch's warp carry (design-far-watch.md 8.4, V 2026-11-29: "if I set it to 10x
    /// during near-watch, when far-watch loads it should also be set as 10x"). The takeover and the
    /// hand-back each run their switch at 1x; the rate the player had is read before the drop and
    /// put back after the switch, by rung on the ladder it was read on, under the limits that hold
    /// at that moment: Parsek's return-point ceiling while the drone owns the warp, stock's own
    /// limits for the ship after the hand-back. Pure: no game reads.
    /// </summary>
    internal static class FarWatchWarpCarry
    {
        internal const string ReasonCarried = "carried";
        internal const string ReasonNothing = "nothing-to-carry";
        internal const string ReasonRefused = "refused";
        internal const string ReasonLimitedTo1x = "limited-to-1x";

        internal const string LimitNone = "none";
        internal const string LimitRateTable = "rate-table";
        internal const string LimitCeiling = "ceiling:return";
        internal const string LimitStock = "stock";

        internal const string RefusalNoSnapshot = "no-snapshot";
        internal const string RefusalPlayerChanged = "player-changed";
        internal const string RefusalPhysicsNotAllowed = "physics-warp-not-allowed";
        internal const string RefusalNoLadder = "no-rate-table";
        internal const string RefusalSwitchPending = "switch-pending";
        internal const string RefusalEndSpawn = "end-spawn";
        internal const string RefusalTimeWarpLocked = "timewarp-locked";
        internal const string RefusalShipNotActive = "ship-not-active";
        internal const string RefusalModeSwitch = "mode-switch-refused";
        internal const string RefusalNewWatch = "superseded-by-new-watch";

        /// <summary>Updates a deferred hand-back carry waits for a TIMEWARP lock to clear.</summary>
        internal const int LockWaitMaxUpdates = 600;

        /// <summary>
        /// Real seconds an aborted start's carry waits before it goes back on the ship. The near
        /// watch is still on the ghost past the takeover distance, so the takeover is tried again
        /// (at once, or after <see cref="FarWatchTakeoverGate.RetrySeconds"/> when refused); that
        /// retry adopts the waiting rate, so a drone that keeps failing to load does not flip the
        /// rate 1x, carried, 1x on every attempt. Must stay above the retry pace.
        /// </summary>
        internal const double AbortRetryHoldSeconds = 3.0;

        /// <summary>The snapshot of a live rate: the rung clamped to its ladder and the rate there.</summary>
        internal static FarWatchWarpSnapshot Capture(int rateIndex, bool physics, float[] railsRates, float[] physicsRates)
        {
            float[] ladder = physics ? physicsRates : railsRates;
            int idx = rateIndex;
            if (ladder != null && ladder.Length > 0)
            {
                if (idx > ladder.Length - 1) idx = ladder.Length - 1;
                if (idx < 0) idx = 0;
            }
            else if (idx < 0)
            {
                idx = 0;
            }
            float rate = ladder != null && idx < ladder.Length ? ladder[idx] : 1f;
            return new FarWatchWarpSnapshot { Valid = true, RateIndex = idx, Physics = physics, Rate = rate };
        }

        /// <summary>
        /// The rung to restore on <paramref name="ladder"/>: the captured rung when the ladder still
        /// holds the captured rate there (the normal case: the same TimeWarp ladder a few frames
        /// later, stock's or a mod's such as BetterTimeWarp); otherwise the highest rung whose rate
        /// is not above the captured one (<paramref name="byRate"/> true), so a changed table never
        /// warps faster than the player had. -1 with no ladder.
        /// </summary>
        internal static int ResolveIndexOnLadder(int capturedIndex, float capturedRate, float[] ladder, out bool byRate)
        {
            byRate = false;
            if (ladder == null || ladder.Length == 0)
                return -1;
            if (capturedIndex >= 0 && capturedIndex < ladder.Length && SameRate(ladder[capturedIndex], capturedRate))
                return capturedIndex;
            byRate = true;
            int best = 0;
            for (int k = 0; k < ladder.Length; k++)
            {
                if (ladder[k] <= capturedRate * (1f + 1e-4f))
                    best = k;
            }
            return best;
        }

        private static bool SameRate(float a, float b)
        {
            return Math.Abs(a - b) <= 1e-3f * Math.Max(1f, Math.Abs(b));
        }

        /// <summary>
        /// Owner ruling 2026-12-01 11:25Z (V: "yes" to "every watch end lands at 1x"): a watch that
        /// ends for its ghost's spawn (the return to the ship, or the fallback switch to the
        /// spawned vessel) also sets 1x. False would leave its rate as the end found it. Defined
        /// here so this type does not reference WatchEndWarp (which forwards it).
        /// </summary>
        internal const bool EndSpawnSwitchResetsWarp = true;

        /// <summary>
        /// The refusal a hand-back hands its pending step (8.4): only the ends that leave the rate
        /// to a switch to another vessel have one (a Switch To the player asked for, and the end
        /// spawn's switch while <see cref="EndSpawnSwitchResetsWarp"/> is off). Every other end either goes on as a near watch (carried) or returns the camera
        /// to the ship (1x, WatchEndWarp.HandBackAction). Null when none.
        /// </summary>
        internal static string HandBackRefusal(FarWatchEndReason reason, bool switchToOtherVessel)
        {
            switch (reason)
            {
                case FarWatchEndReason.SwitchRequested:
                    return switchToOtherVessel ? RefusalSwitchPending : null;
                case FarWatchEndReason.EndSpawnSwitch:
                case FarWatchEndReason.GhostSpawned:
                    return EndSpawnSwitchResetsWarp ? null : RefusalEndSpawn;
                default:
                    return null;
            }
        }

        /// <summary>
        /// One idle Update of a pending hand-back carry, in this order: the ship's settle check
        /// still armed waits (the guard that keeps a rate off a landed ship before it unpacked and
        /// settled); an aborted start's carry waits <see cref="AbortRetryHoldSeconds"/> for the
        /// takeover's retry; a refusal already decided goes at once; a ship that does not hold
        /// focus refuses <see cref="RefusalShipNotActive"/>; a TIMEWARP lock waits until the
        /// <see cref="LockWaitMaxUpdates"/>th locked Update (<paramref name="lockWaits"/> counts the
        /// earlier ones) and then refuses <see cref="RefusalTimeWarpLocked"/>.
        /// </summary>
        internal static FarWatchHandbackWarpStep DecideHandbackStep(bool settleArmed, FarWatchWarpCarryMoment moment,
            double heldRealSeconds, string refusal, bool shipActive, bool timeWarpLocked, int lockWaits,
            out string refusalOut)
        {
            refusalOut = refusal;
            if (settleArmed)
                return FarWatchHandbackWarpStep.WaitSettle;
            if (moment == FarWatchWarpCarryMoment.Abort && refusal == null && heldRealSeconds < AbortRetryHoldSeconds)
                return FarWatchHandbackWarpStep.WaitRetry;
            if (refusal != null)
                return FarWatchHandbackWarpStep.Go;
            if (!shipActive)
            {
                refusalOut = RefusalShipNotActive;
                return FarWatchHandbackWarpStep.Go;
            }
            if (timeWarpLocked)
            {
                if (lockWaits + 1 < LockWaitMaxUpdates)
                    return FarWatchHandbackWarpStep.WaitLock;
                refusalOut = RefusalTimeWarpLocked;
            }
            return FarWatchHandbackWarpStep.Go;
        }

        /// <summary>The wait token of a step, also the tail of its rate-limit key.</summary>
        internal static string StepToken(FarWatchHandbackWarpStep step)
        {
            switch (step)
            {
                case FarWatchHandbackWarpStep.WaitSettle: return "settle";
                case FarWatchHandbackWarpStep.WaitRetry: return "takeover-retry";
                case FarWatchHandbackWarpStep.WaitLock: return "timewarp-lock";
                default: return "go";
            }
        }

        /// <summary>
        /// The wait line, rate-limited per wait reason: <c>far watch warp carry waiting for=&lt;settle|
        /// takeover-retry|timewarp-lock&gt; at=&lt;moment&gt; rateIndex=&lt;idx&gt; &lt;rails|physics&gt; lockWaits=&lt;n&gt;</c>.
        /// </summary>
        internal static string FormatWaitLine(FarWatchHandbackWarpStep step, FarWatchWarpCarryMoment at,
            FarWatchWarpSnapshot from, int lockWaits)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "far watch warp carry waiting for={0} at={1} rateIndex={2} {3} lockWaits={4}",
                StepToken(step), MomentToken(at), from.RateIndex.ToString(ic), ModeToken(from.Physics),
                lockWaits.ToString(ic));
        }

        /// <summary>
        /// Whether a new watch takes over a pending carry's rate: the live rate is still the
        /// switch's 1x and the carry has a rate to give.
        /// </summary>
        internal static bool AdoptsPendingCarry(FarWatchWarpSnapshot live, FarWatchWarpSnapshot carried)
        {
            return live.Valid && live.RateIndex == 0 && carried.Valid && carried.RateIndex > 0;
        }

        /// <summary>
        /// The rate a hand-back carries: the takeover's snapshot while its carry has not run yet (an
        /// end during Spawning or HandoverOut, when the live rate is still the takeover's 1x),
        /// otherwise the live rate.
        /// </summary>
        internal static FarWatchWarpSnapshot HandBackFrom(bool takeoverPending, FarWatchWarpSnapshot takeover,
            FarWatchWarpSnapshot live, out bool fromTakeover)
        {
            fromTakeover = takeoverPending && takeover.Valid;
            return fromTakeover ? takeover : live;
        }

        /// <summary>
        /// The carry plan at the moment the rate goes back. <paramref name="liveIndex"/> is the rung
        /// now (the carry only replaces the 1x the switch set: any other rung is the player's own
        /// change and stands); <paramref name="railsCeilingIndex"/> is Parsek's return-point
        /// ceiling on the rails ladder, or -1 for none; <paramref name="physicsAllowed"/> is stock's
        /// own permission for physics warp (<c>CanTimeWarpLow</c>).
        /// </summary>
        internal static FarWatchWarpCarryPlan Plan(FarWatchWarpSnapshot from, int liveIndex,
            float[] railsRates, float[] physicsRates, int railsCeilingIndex, bool physicsAllowed, string refusal)
        {
            var p = new FarWatchWarpCarryPlan { Apply = false, RateIndex = 0, Physics = false, LimitedBy = LimitNone };
            if (!from.Valid)
                return Refused(p, RefusalNoSnapshot);
            if (from.RateIndex <= 0)
            {
                p.Reason = ReasonNothing;
                return p;
            }
            if (refusal != null)
                return Refused(p, refusal);
            if (liveIndex != 0)
                return Refused(p, RefusalPlayerChanged);
            if (from.Physics && !physicsAllowed)
                return Refused(p, RefusalPhysicsNotAllowed);
            bool byRate;
            int idx = ResolveIndexOnLadder(from.RateIndex, from.Rate, from.Physics ? physicsRates : railsRates, out byRate);
            if (idx < 0)
                return Refused(p, RefusalNoLadder);
            if (byRate)
                p.LimitedBy = LimitRateTable;
            if (!from.Physics && railsCeilingIndex >= 0 && idx > railsCeilingIndex)
            {
                idx = railsCeilingIndex;
                p.LimitedBy = LimitCeiling;
            }
            p.Physics = from.Physics;
            p.RateIndex = idx;
            if (idx <= 0)
            {
                p.Reason = ReasonLimitedTo1x;
                return p;
            }
            p.Apply = true;
            p.Reason = ReasonCarried;
            return p;
        }

        private static FarWatchWarpCarryPlan Refused(FarWatchWarpCarryPlan p, string refusal)
        {
            p.Reason = ReasonRefused;
            p.Refusal = refusal;
            return p;
        }

        internal static string MomentToken(FarWatchWarpCarryMoment at)
        {
            switch (at)
            {
                case FarWatchWarpCarryMoment.Takeover: return "takeover";
                case FarWatchWarpCarryMoment.HandBack: return "hand-back";
                case FarWatchWarpCarryMoment.NearExit: return "near-exit";
                case FarWatchWarpCarryMoment.Loss: return "loss";
                default: return "abort";
            }
        }

        internal static string ModeToken(bool physics)
        {
            return physics ? "physics" : "rails";
        }

        /// <summary>
        /// The carry's one Info line: <c>far watch warp carry: from=&lt;idx&gt; &lt;rails|physics&gt;
        /// to=&lt;idx&gt; &lt;rails|physics&gt; at=&lt;takeover|hand-back|abort&gt; reason=&lt;r&gt;
        /// limitedBy=&lt;l&gt; refusal=&lt;token|none&gt; fromRate=&lt;x&gt; toRate=&lt;x&gt;</c>.
        /// </summary>
        internal static string FormatCarryLine(FarWatchWarpSnapshot from, int toIndex, bool toPhysics, float toRate,
            FarWatchWarpCarryMoment at, FarWatchWarpCarryPlan plan)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "far watch warp carry: from={0} {1} to={2} {3} at={4} reason={5} limitedBy={6} refusal={7} fromRate={8} toRate={9}",
                from.RateIndex.ToString(ic), ModeToken(from.Physics), toIndex.ToString(ic), ModeToken(toPhysics),
                MomentToken(at), plan.Reason ?? "none", plan.LimitedBy ?? LimitNone, plan.Refusal ?? "none",
                from.Rate.ToString("0.##", ic), toRate.ToString("0.##", ic));
        }
    }
}
