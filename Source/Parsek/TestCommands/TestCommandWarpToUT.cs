using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The two-phase <c>WarpToUT</c> completion outcome (RF-12 / phase 4). Unlike
    /// <see cref="JumpCompletionDecision"/> - whose jump lands the clock synchronously -
    /// a warp advances the clock over many frames while the vessel TRAVELS its
    /// trajectory, so the completion is a poll, not a settle.
    /// </summary>
    internal enum WarpCompletionDecision
    {
        /// <summary>The clock has not reached the target, or warp has not returned to
        /// 1x, or the settle window has not drained.</summary>
        StillWaiting,

        /// <summary>Target reached, warp back at rate index 0, settle drained: terminal
        /// OK.</summary>
        CompleteOk,

        /// <summary>Budget expired before the clock reached the target (a rate clamp the
        /// verb cannot lift - a stock altitude limit, a vessel under acceleration - makes
        /// a long span unreachable in the budget): terminal ERROR
        /// (msg=<c>warp-timeout</c>).</summary>
        WarpTimeout,
    }

    /// <summary>
    /// Which stock warp ladder a <c>WarpToUT</c> drives. <see cref="Auto"/> (the arg
    /// absent) keeps the verb's original behaviour: whichever ladder stock is on, re-read
    /// every frame. <see cref="Physics"/> (<c>ladder=phys</c>) puts stock in physics warp
    /// (<c>TimeWarp.Modes.LOW</c>, 1x-4x on the stock ladder) and holds it there for
    /// the whole warp, so a lane can replay ghosts under PHYSICS warp in a place where
    /// stock would otherwise choose rails (vacuum, or landed and still).
    /// </summary>
    internal enum WarpLadderMode
    {
        Auto,
        Physics,
    }

    /// <summary>
    /// The per-frame outcome of a <c>detach=true</c> WarpToUT that already answered OK and
    /// keeps warping with no FIFO head waiting on it
    /// (<see cref="TestCommandWarpToUT.DecideDetachedWarp"/>).
    /// </summary>
    internal enum DetachedWarpDecision
    {
        /// <summary>The clock has not reached the target and the budget has not run out:
        /// step the ladder.</summary>
        Continue,

        /// <summary>The clock reached the target: drop to 1x and end.</summary>
        Arrived,

        /// <summary>The WarpToUT budget expired first: drop to 1x and end with a Warn.</summary>
        Timeout,
    }

    /// <summary>
    /// Pure decision + payload helpers for the forward-only, REAL-TIME-ADVANCING
    /// <c>WarpToUT</c> verb.
    ///
    /// <para><b>Scenes.</b> FLIGHT, the Space Center and the Tracking Station (the
    /// dispatcher's <c>RequiresWarpScene</c> row): stock keeps a <c>TimeWarp</c>
    /// controller in all three (its own KSC / TS warp buttons and
    /// <c>UIWarpToNextMorning</c> drive it there), and outside FLIGHT stock's
    /// <c>setRate</c> applies no vessel clamp. With <c>maxRate=1</c> the verb is a
    /// deterministic 1x wait until the clock reaches the target in any of the three.</para>
    ///
    /// <para><b>Why this is not a second spelling of TimeJump.</b> <c>TimeJump</c> is an
    /// EPOCH SHIFT: <c>ParsekFlight.TimeJumpTo</c> -&gt; <c>TimeJumpManager.ExecuteJump</c>
    /// stops warp and moves the clock instantly with frozen relative positions
    /// (SMA/ecc/inc unchanged, MNA-at-epoch shifted by the delta). The clock moves; the
    /// vessel does not travel. <c>WarpToUT</c> drives the stock rails rate ladder
    /// (<c>TimeWarp.SetRate</c>) so the world SIMULATES forward - the vessel flies its
    /// trajectory, re-enters, and can impact. That difference is the whole reason the
    /// verb exists: RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT named the epoch shift
    /// as the reason no seam path could crash a re-fly, and this is the instrument that
    /// answers it. It is deliberately GENERAL - any lane that wants real elapsed game
    /// time (a decaying orbit, a descent, a burn coast) can drive it.</para>
    ///
    /// <para><b>The ladder is advisory, the read-back is truth.</b> Stock owns the real
    /// clamps (a body's rails altitude limit, a vessel under acceleration, an SOI
    /// transition guard) and applies them inside <c>TimeWarp.SetRate</c>. This class
    /// selects a rate the CALLER asked for, bounded by a ceiling and by the optional
    /// <c>maxRate</c> cap; the applier then reads <c>TimeWarp.CurrentRateIndex</c> back
    /// and logs both. A clamp is therefore NOT a refusal - it is a slower warp, and the
    /// verb's budget is what bounds it. Only a warp that cannot be driven at all
    /// (no <c>TimeWarp</c> controller, a stock input lock on TIMEWARP) is REJECTED.</para>
    ///
    /// <para><b>There are TWO ladders and the caller passes whichever is live.</b> Stock
    /// keeps <c>warpRates</c> (rails) and <c>physicsWarpRates</c> (physics warp,
    /// <c>TimeWarp.Modes.LOW</c>) as separate arrays with the SAME index space and very
    /// different values - rails index 3 is 50x, physics index 3 is 4x. RF-12W's reading
    /// run 2 logged <c>rateIndex=3 rate=4</c> inside the atmosphere, which is what
    /// surfaced the pair. This class takes the ladder as a parameter and never reads
    /// either array itself, so the mode question belongs entirely to the applier
    /// (<c>SafeWarpRates</c> / <c>SafeMaxRateIndexForActiveVessel</c>) and the selection
    /// math stays a pure function of whatever rungs it is handed.</para>
    ///
    /// <para><b>The ladder lowers itself.</b> <see cref="SelectRateIndex"/> raises the warp to
    /// a rung only with at least <see cref="MinRealSecondsAtRate"/> REAL seconds of running at
    /// it left, and keeps a rung (or steps down to one) only while
    /// <see cref="HoldMinRealSeconds"/> remain (<see cref="BottomRungMinRealSeconds"/> on the
    /// bottom rung), so as the target nears the selection walks back down the ladder and reaches
    /// index 0 in the last few game-seconds; every downshift is instant
    /// (<see cref="ShouldSetRateInstantly"/>). That is the mirror-direction guarantee (a
    /// verb that raises warp must lower it deterministically): the ladder lowers on approach,
    /// the applier force-sets rate 0 the instant the target is reached, AND the timeout /
    /// exception paths force rate 0 before their terminal, so no path leaves the game
    /// warped.</para>
    ///
    /// <para><b>detach=true.</b> The same warp, reported OK as soon as the first ladder step
    /// was applied, so later seam steps (a part-menu press, a tank read) run while the clock
    /// is still warping, the way a player toggles a converter in rails warp. The addon keeps
    /// stepping the same ladder from its own Update and drops to 1x at the target exactly as
    /// the blocking form does (<see cref="DecideDetachedWarp"/>); a later WarpToUT takes the
    /// warp over, a clock-moving verb (<see cref="DetachedWarpYieldsTo"/>) or a scene change
    /// ends it at 1x.</para>
    ///
    /// Kept pure so every cell is xUnit-covered without a live KSP scene.
    /// </summary>
    internal static class TestCommandWarpToUT
    {
        /// <summary>Tolerance (seconds) on "the clock reached the target". A warp lands
        /// the clock on a physics frame boundary, never exactly, so this absorbs one
        /// frame at 1x plus double representation.</summary>
        internal const double UtToleranceSeconds = 0.25;

        /// <summary>Poll frames the applier waits after the clock reached the target AND
        /// warp returned to 1x, so the un-warp settle (ghost spawn queue, the physics
        /// re-pack) drains before the terminal OK. Mirrors
        /// <c>TestCommandTimeJump.SettleFrames</c>.</summary>
        internal const int SettleFrames = 3;

        /// <summary>Generous absolute bound (seconds) on a resolved target UT, verbatim
        /// from <c>TestCommandTimeJump.MaxAbsTargetUt</c>: a target outside
        /// <c>[-MaxAbsTargetUt, +MaxAbsTargetUt]</c> (or a non-finite one) is an author
        /// fault and is REJECTED before it can reach <c>TimeWarp</c>.</summary>
        internal const double MaxAbsTargetUt = 1e12;

        /// <summary>
        /// The minimum REAL seconds a rate must be able to run for before the ladder goes UP to
        /// it. Mirrors stock's own <c>WarpTo</c> default <c>minTimeWarping = 2.5</c>, which stock
        /// too reads once, to pick the peak rate (decompiled <c>getMaxWarpRateForTravel</c>). It
        /// decides which rungs a warp of a given span reaches, so lowering it would run lanes at
        /// rates they have never run at; the way down has its own margin
        /// (<see cref="HoldMinRealSeconds"/>).
        /// </summary>
        internal const double MinRealSecondsAtRate = 2.5;

        /// <summary>
        /// The minimum REAL seconds a rung above the bottom one must still be able to run for the
        /// warp to STAY on it, or to step down to it. At 2.5 s here a tenfold step (100x to 10x,
        /// 1000x to 100x) held the lower rung for 22.5 real seconds, and the way down from 1000x
        /// took 42 s; at 0.5 s the lower rung holds 4.5 s and the way down takes 10.
        ///
        /// <para>Why it cannot overshoot. Rails warp moves UT by 0.02 s times the rate per fixed
        /// step (decompiled <c>Planetarium.FixedUpdate</c>, <c>TimeWarp.updateRate</c>) and Unity
        /// caps the fixed steps of one rendered frame at Time.maximumDeltaTime
        /// (<c>GameSettings.PHYSICS_FRAME_DT_LIMIT</c>: 0.03 s on the harness instance, 0.04 s
        /// stock default), so a hitch cannot skip game time. The last frame at rung R starts with
        /// at least <c>R * 0.5</c> game-seconds left and advances <c>R * dt</c>, so it reaches the
        /// arrival latch only when <c>dt &gt;= 0.5 - 0.25 / R</c>: 0.475 s at 10x, 0.417 s at the
        /// physics ladder's 3x. The longest advance measured in 1,835 archived step-downs is
        /// 0.040 s on rails and 0.060 s in physics warp. The final approach is therefore the same
        /// 2.5 game-seconds at 1x as before.</para>
        ///
        /// <para>A smaller value still would not overshoot, but halving it to 0.25 s saves only
        /// about an eighth more (0.5 s takes most of what there is) and halves again the time a
        /// warp spends at or under 50x before its target, where the ghosts are drawn.</para>
        /// </summary>
        internal const double HoldMinRealSeconds = 0.5;

        /// <summary>
        /// The minimum REAL seconds for the BOTTOM rung only (<see cref="BottomRungIndex"/>:
        /// the lowest rate above 1x on the ladder handed in - rails 5x, physics 2x), both to
        /// enter it and to stay on it. At 2.5 s the bottom rung
        /// dropped to 1x with <c>5 * 2.5 = 12.5</c> game-seconds left on rails (measured
        /// 12.2-12.3 s of 1x tail on every capped rails warp) and <c>2 * 2.5 = 5</c> on the
        /// physics ladder (measured 4.8 s); at 0.5 s the tail is 2.5 and 1.0 game-seconds.
        ///
        /// <para>Why it cannot overshoot: the last frame that selects the bottom rung R leaves
        /// at least <c>R * 0.5</c> game-seconds, and one frame at R advances the clock by
        /// <c>R * dt</c>. The clock can only reach the arrival latch
        /// (<see cref="UtToleranceSeconds"/>) while still at R when
        /// <c>R * dt &gt;= R * 0.5 - 0.25</c>, i.e. a frame of at least 0.45 s at 5x or 0.375 s
        /// at 2x. Unity caps the fixed steps per render frame at Time.maximumDeltaTime, which
        /// GameSettings.ApplySettings sets to PHYSICS_FRAME_DT_LIMIT (decompiled; default 0.04 s,
        /// 0.03 s on the harness instance), and rails warp advances UT per fixed step, so a hitch
        /// cannot skip game time. Even a pessimistic 0.12 s frame advances 0.6 game-s at 5x
        /// (leaving 1.9 s) and 0.24 at 2x (leaving 0.76 s), both above the 0.25 s latch, so the
        /// warp always crosses into 1x before the latch and the final approach is a 1x frame, as
        /// before.</para>
        /// </summary>
        internal const double BottomRungMinRealSeconds = 0.5;

        /// <summary>The <c>maxRate</c> value meaning "no cap" (the arg was absent).</summary>
        internal const double UncappedMaxRate = 0.0;

        // ----- Refusal reasons (the response msg token, verbatim) -----

        /// <summary><c>ut</c> absent or unparseable under InvariantCulture.</summary>
        internal const string MissingTargetReason = "missing-warp-target";

        /// <summary>A parsed target that is non-finite or absurd in magnitude.</summary>
        internal const string TargetOutOfRangeReason = "target-out-of-range";

        /// <summary>The target is not strictly in the future.</summary>
        internal const string BackwardWarpReason = "backward-warp";

        /// <summary><c>maxRate</c> present but unparseable or below 1.</summary>
        internal const string MaxRateInvalidReason = "max-rate-invalid";

        /// <summary>No <c>TimeWarp</c> controller in the scene: nothing to drive.</summary>
        internal const string WarpUnavailableReason = "warp-unavailable";

        /// <summary>A stock input lock owns TIMEWARP (a modal dialog, a scene
        /// transition), so a driven rate change would be silently swallowed.</summary>
        internal const string WarpLockedReason = "warp-locked";

        /// <summary>The completion budget expired before the clock reached the target.</summary>
        internal const string WarpTimeoutReason = "warp-timeout";

        /// <summary><c>ladder</c> present but not a known ladder token.</summary>
        internal const string WarpModeInvalidReason = "warp-ladder-invalid";

        /// <summary><c>ladder=phys</c> in a game whose difficulty settings forbid physics
        /// warp (<c>GameParameters.Flight.CanTimeWarpLow</c>, the same gate stock's own
        /// physics-warp button reads).</summary>
        internal const string PhysicsWarpDisallowedReason = "physics-warp-disallowed";

        /// <summary><c>ladder=phys</c> outside FLIGHT. Physics warp is a flight-scene mode
        /// (stock's LOW ladder steps the vessel's physics); the Space Center and the
        /// Tracking Station run the rails ladder only, so a physics request there is the
        /// spec's fault and is refused rather than run as a rails wait.</summary>
        internal const string PhysicsWarpNotInFlightReason = "physics-warp-not-in-flight";

        /// <summary>The <c>ladder</c> token that selects the physics ladder.</summary>
        internal const string PhysicsModeToken = "phys";

        // ----- detach=true: the non-blocking warp -----

        /// <summary>The OPTIONAL arg that detaches the warp from the FIFO head.</summary>
        internal const string DetachKey = "detach";

        /// <summary>The one value <c>detach</c> takes (closed, case-sensitive, like
        /// <c>PartAction all=true</c>).</summary>
        internal const string DetachTrueToken = "true";

        /// <summary><c>detach</c> present but not exactly <see cref="DetachTrueToken"/>
        /// (a TOML bool reaches the wire as <c>True</c> and lands here).</summary>
        internal const string DetachInvalidReason = "warp-detach-invalid";

        /// <summary>The <c>reason=</c> of the line that ends a detached warp because a
        /// later WarpToUT (blocking or detached) took the warp over.</summary>
        internal const string DetachedEndSuperseded = "superseded";

        /// <summary>The <c>reason=</c> of the line that ends a detached warp on a scene
        /// change request or a level load (a LoadGame, a scene exit).</summary>
        internal const string DetachedEndSceneChange = "scene-change";

        /// <summary>The <c>reason=</c> of the line that ends a detached warp because a verb
        /// that moves the clock itself (<see cref="DetachedWarpYieldsTo"/>) is about to
        /// run.</summary>
        internal const string DetachedEndYield = "yield";

        // ----- The post-load physics hold (a DEFER, not a refusal) -----

        /// <summary>The input-lock id stock's <c>Vessel.AddPhysicsHoldLock</c> registers
        /// on a vessel load (decompiled KSP 1.12.5: <c>Vessel.Load</c> /
        /// <c>Vessel.Initialize</c> add it, <c>GoOffRails</c> / <c>CheckGroundCollision</c>
        /// / <c>Die</c> / <c>OnDestroy</c> remove it). Its mask covers TIMEWARP, so between a
        /// flight load and the vessel's unpack (measured 1.0-1.2 s after OnFlightReady)
        /// every warp request is locked out.</summary>
        internal const string StockPhysicsHoldLockId = "physicsHold";

        /// <summary>The dispatch DEFER reason while the ONLY TIMEWARP lock holder is
        /// <see cref="StockPhysicsHoldLockId"/>: the hold lifts on its own at the unpack, so
        /// the verb waits for it instead of answering <see cref="WarpLockedReason"/>.</summary>
        internal const string PhysicsHoldDeferReason = "warp-physics-hold";

        /// <summary>How long (wall seconds) a WarpToUT head defers on a physics-hold-only
        /// lock before it executes anyway and the feasibility gate refuses it
        /// <see cref="WarpLockedReason"/>. The hold is measured at about one second; a
        /// hold still standing after thirty is not the transient one (a vessel that never
        /// unpacks), so the verb answers the same refusal it always did.</summary>
        internal const double PhysicsHoldDeferMaxSeconds = 30.0;

        /// <summary>
        /// True when the TIMEWARP lock is held by stock's transient post-load physics hold
        /// and nothing else: <paramref name="holders"/> is
        /// <see cref="FormatTimeWarpLockHolders"/>'s output, which is sorted and
        /// comma-joined, so exactly <see cref="StockPhysicsHoldLockId"/> means it is the
        /// sole holder. A modal dialog's lock, a <c>none</c> answer (a bare
        /// <c>lockMask</c> write with no stack entry) or any second holder is a genuine
        /// lock and reads false.
        /// </summary>
        internal static bool IsTransientPhysicsHoldOnly(bool timeWarpLocked, string holders)
            => timeWarpLocked && string.Equals(holders, StockPhysicsHoldLockId, StringComparison.Ordinal);

        /// <summary>
        /// The dispatch decision for the post-load physics hold: DEFER while the lock is the
        /// transient hold alone and has stood for less than
        /// <see cref="PhysicsHoldDeferMaxSeconds"/>; otherwise let the verb execute (its
        /// feasibility gate then answers any lock still standing with
        /// <see cref="WarpLockedReason"/>, the pre-existing refusal).
        /// </summary>
        internal static bool ShouldDeferForPhysicsHold(bool physicsHoldOnly, double heldSeconds)
            => physicsHoldOnly
               && !double.IsNaN(heldSeconds)
               && heldSeconds < PhysicsHoldDeferMaxSeconds;

        /// <summary>
        /// The scene feasibility gate, evaluated after <see cref="EvaluateFeasibility"/> and
        /// <see cref="EvaluateModeFeasibility"/>: outside FLIGHT only the rails ladder runs,
        /// so <see cref="WarpLadderMode.Physics"/> is refused
        /// <see cref="PhysicsWarpNotInFlightReason"/>. Never refuses in FLIGHT, so the
        /// FLIGHT contract is unchanged.
        /// </summary>
        internal static string EvaluateSceneFeasibility(WarpLadderMode mode, bool inFlight)
        {
            if (!inFlight && mode == WarpLadderMode.Physics)
                return PhysicsWarpNotInFlightReason;
            return null;
        }

        /// <summary>
        /// Pure forward-warp gate (strictly <c>target &gt; now</c>). A backward or zero
        /// target is a DRIVER refusal (the orchestrator asked to warp into the past),
        /// never a Parsek defect. Mirrors <c>TestCommandTimeJump.IsForwardJump</c>.
        /// </summary>
        internal static bool IsForwardWarp(double nowUT, double targetUT)
            => targetUT > nowUT;

        /// <summary>
        /// Resolve the ABSOLUTE target UT from <c>ut</c> (InvariantCulture float).
        /// Deliberately absolute-only, unlike <c>TimeJump</c>'s <c>ut</c>/<c>deltaSeconds</c>
        /// pair: a warp's own duration depends on the clamps stock applies, so a
        /// delta-relative target would land somewhere the spec author cannot name in a
        /// log contract. Absent / unparseable fails <see cref="MissingTargetReason"/>
        /// (a locale comma such as <c>600,0</c> fails: InvariantCulture only); non-finite
        /// or absurd fails <see cref="TargetOutOfRangeReason"/>. Returns
        /// <c>double.NaN</c> on failure.
        /// </summary>
        internal static double ResolveTargetUt(string utArg, out string error)
        {
            if (string.IsNullOrEmpty(utArg))
            {
                error = MissingTargetReason;
                return double.NaN;
            }

            if (!double.TryParse(utArg, NumberStyles.Float, CultureInfo.InvariantCulture, out double target))
            {
                error = MissingTargetReason;
                return double.NaN;
            }

            // net472 has no double.IsFinite, so test NaN / Infinity explicitly.
            if (double.IsNaN(target) || double.IsInfinity(target) || Math.Abs(target) > MaxAbsTargetUt)
            {
                error = TargetOutOfRangeReason;
                return double.NaN;
            }

            error = null;
            return target;
        }

        /// <summary>
        /// Resolve the OPTIONAL <c>maxRate</c> cap. Absent yields
        /// <see cref="UncappedMaxRate"/> (0, meaning "whatever the ladder and stock
        /// allow"). Present must parse under InvariantCulture and be at least 1 -
        /// anything else is <see cref="MaxRateInvalidReason"/>, fail-closed rather than
        /// ignored, so a mis-typed cap can never read as an uncapped warp. Returns
        /// <c>double.NaN</c> on failure.
        /// </summary>
        internal static double ResolveMaxRate(string maxRateArg, out string error)
        {
            if (string.IsNullOrEmpty(maxRateArg))
            {
                error = null;
                return UncappedMaxRate;
            }

            if (!double.TryParse(maxRateArg, NumberStyles.Float, CultureInfo.InvariantCulture, out double cap)
                || double.IsNaN(cap) || double.IsInfinity(cap) || cap < 1.0)
            {
                error = MaxRateInvalidReason;
                return double.NaN;
            }

            error = null;
            return cap;
        }

        /// <summary>
        /// Resolve the OPTIONAL <c>ladder</c> arg. Absent (or empty) is
        /// <see cref="WarpLadderMode.Auto"/>, the verb's original behaviour; the exact token
        /// <see cref="PhysicsModeToken"/> is <see cref="WarpLadderMode.Physics"/>. Anything
        /// else is <see cref="WarpModeInvalidReason"/>, FAIL-CLOSED like <c>maxRate</c>, so a
        /// mis-typed ladder can never silently run a rails warp on a lane that claims physics
        /// warp.
        /// </summary>
        internal static WarpLadderMode ResolveWarpMode(string modeArg, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(modeArg))
                return WarpLadderMode.Auto;
            if (string.Equals(modeArg, PhysicsModeToken, StringComparison.Ordinal))
                return WarpLadderMode.Physics;
            error = WarpModeInvalidReason;
            return WarpLadderMode.Auto;
        }

        /// <summary>
        /// Resolve the OPTIONAL <c>detach</c> arg. Absent (or empty) is false, the verb's
        /// blocking form; exactly <see cref="DetachTrueToken"/> is true; anything else is
        /// <see cref="DetachInvalidReason"/>, FAIL-CLOSED, so a mis-typed detach can never
        /// silently hold the FIFO head for the whole warp on a lane that meant to act during
        /// it.
        /// </summary>
        internal static bool ResolveDetach(string detachArg, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(detachArg)) return false;
            if (string.Equals(detachArg, DetachTrueToken, StringComparison.Ordinal)) return true;
            error = DetachInvalidReason;
            return false;
        }

        /// <summary>
        /// The verbs a running detached warp yields to: each moves the clock by itself
        /// (<c>TimeJump</c> and <c>StartLoopPlayback</c> run <c>TimeJumpManager.ExecuteJump</c>,
        /// which stops warp before its epoch shift; <c>RealSpawn</c> presses Real Spawn
        /// Control's warp-to-recording-end, the same jump). A detached warp still stepping its
        /// ladder would re-raise the rate on the frame after the jump. A <c>WarpToUT</c> is not
        /// listed: it takes the warp over inside its own executor, and only once its args
        /// passed, so a refused second warp leaves the first one running. Scene-changing verbs
        /// are not listed either: the scene-change handler ends the detached warp for every
        /// one of them.
        /// </summary>
        internal static bool DetachedWarpYieldsTo(string verb)
            => string.Equals(verb, "TimeJump", StringComparison.Ordinal)
               || string.Equals(verb, "StartLoopPlayback", StringComparison.Ordinal)
               || string.Equals(verb, TestCommandRealSpawn.Verb, StringComparison.Ordinal);

        /// <summary>
        /// The per-frame decision for a DETACHED warp (no FIFO head waits on it). Arrived
        /// once the clock reached the target (the same one-sided latch as the blocking form);
        /// otherwise Timeout once the WarpToUT budget expired, measured from the detached
        /// start; otherwise Continue (step the ladder). Arrived wins over Timeout on the same
        /// frame: a warp that got there is not a timeout. No settle window: nothing is waiting
        /// to be ordered after it.
        /// </summary>
        internal static DetachedWarpDecision DecideDetachedWarp(
            double currentUT, double targetUT, double toleranceSeconds,
            double elapsedSeconds, double budgetSeconds)
        {
            if (HasReached(currentUT, targetUT, toleranceSeconds)) return DetachedWarpDecision.Arrived;
            if (elapsedSeconds >= budgetSeconds) return DetachedWarpDecision.Timeout;
            return DetachedWarpDecision.Continue;
        }

        /// <summary>
        /// The OK payload a <c>detach=true</c> WarpToUT answers with as soon as its first
        /// ladder step was applied: <c>detached=true</c>, the captured target, the start UT,
        /// the rung requested and the rung stock applied (read back at once: stock's
        /// <c>setRate</c> moves the index on the call, while the rate itself eases up over the
        /// next frames), and the rate read at that moment. InvariantCulture round-trip.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildDetachedPayload(
            double targetUT, double startUT, int requestedIndex, int appliedIndex, double rate)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("detached", DetachTrueToken),
                new KeyValuePair<string, string>("target", targetUT.ToString("R", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("startUT", startUT.ToString("R", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("requested", requestedIndex.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("applied", appliedIndex.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("rate", rate.ToString("R", CultureInfo.InvariantCulture)),
            };

        /// <summary>
        /// The physics-mode feasibility gate: a <see cref="WarpLadderMode.Physics"/> request in
        /// a game that forbids physics warp is refused up front rather than run as a rails
        /// warp. Returns the refusal reason or <c>null</c>. <see cref="WarpLadderMode.Auto"/>
        /// never refuses here.
        /// </summary>
        internal static string EvaluateModeFeasibility(WarpLadderMode mode, bool physicsWarpAllowed)
        {
            if (mode == WarpLadderMode.Physics && !physicsWarpAllowed)
                return PhysicsWarpDisallowedReason;
            return null;
        }

        /// <summary>
        /// Whether the applier must (re)put stock in physics warp before requesting
        /// <paramref name="desiredIndex"/>. True only for a <see cref="WarpLadderMode.Physics"/>
        /// request, while stock is NOT in physics warp, and for a rung above 1x.
        ///
        /// <para>The rung term is what keeps this from fighting stock every frame: stock's
        /// <c>TimeWarp.Update</c> switches physics warp back to rails by itself whenever the
        /// rate index is at or below <c>maxModeSwitchRate_index</c> and the vessel is in
        /// vacuum or landed and still (decompiled, KSP 1.12.5). At rung 0 that switch is
        /// harmless (1x is 1x on both ladders), so re-asserting there would only flip the
        /// mode back and forth; above rung 0 a switched mode would read the RAILS rung
        /// (index 1 is 5x rails, 2x physics), which is exactly what a physics lane must not
        /// run.</para>
        /// </summary>
        internal static bool ShouldAssertPhysicsMode(WarpLadderMode mode, bool stockInPhysicsWarp, int desiredIndex)
            => mode == WarpLadderMode.Physics && !stockInPhysicsWarp && desiredIndex > 0;

        /// <summary>
        /// The up-front feasibility gate, in evaluation order. Returns the refusal reason
        /// or <c>null</c> when the warp can be driven. Deliberately SHORT: a rate clamp
        /// (altitude limit, acceleration, SOI guard) is not listed, because stock applies
        /// those INSIDE SetRate and the honest consequence is a slower warp, not a
        /// refusal - see the class remarks.
        /// </summary>
        internal static string EvaluateFeasibility(bool warpControllerPresent, bool warpLocked)
        {
            if (!warpControllerPresent) return WarpUnavailableReason;
            if (warpLocked) return WarpLockedReason;
            return null;
        }

        /// <summary>
        /// True when the cap is exactly 1x (<c>maxRate=1</c>): the 1x wait. Such a warp
        /// never requests a rate above index 0 (<see cref="SelectRateIndex"/> returns 0 for
        /// it on any ladder), so a TIMEWARP input lock cannot affect it and the verb neither
        /// refuses <see cref="WarpLockedReason"/> nor waits out the physics hold for it.
        /// Measured why it matters: RF-7T's Tracking Station dwell met stock's new-game
        /// tutorial lock (<c>intro_TS</c>, <c>ScenarioNewGameIntro.TSTutorialSetup</c>'s
        /// TRACKINGSTATION_ALL lock), which holds until a player dismisses the popup, while
        /// the clock itself runs at 1x (the popup is non-modal and sets no pause or time
        /// scale).
        /// </summary>
        internal static bool OneXWaitIgnoresTimeWarpLock(double maxRateCap)
            => maxRateCap == 1.0;

        /// <summary>
        /// <see cref="EvaluateFeasibility(bool, bool)"/> with the cap: a missing controller
        /// still refuses, a TIMEWARP lock refuses only when the cap is not exactly 1x
        /// (<see cref="OneXWaitIgnoresTimeWarpLock"/>). For any other cap (or none) this is
        /// the two-argument gate verbatim, so a real warp's refusals are unchanged.
        /// </summary>
        internal static string EvaluateFeasibility(bool warpControllerPresent, bool warpLocked, double maxRateCap)
            => EvaluateFeasibility(
                warpControllerPresent, warpLocked && !OneXWaitIgnoresTimeWarpLock(maxRateCap));

        /// <summary>
        /// The 1x-wait test on the raw <c>maxRate</c> arg, for the dispatcher (which holds the
        /// parsed command, not the resolved cap): true only when the arg parses as exactly 1.
        /// An absent or invalid arg reads false, so the physics-hold defer still applies to it.
        /// </summary>
        internal static bool IsOneXWaitArg(string maxRateArg)
        {
            double cap = ResolveMaxRate(maxRateArg, out string error);
            return error == null && OneXWaitIgnoresTimeWarpLock(cap);
        }

        /// <summary>
        /// The ids of the input locks whose mask includes <paramref name="timeWarpMask"/>,
        /// sorted ordinally and comma-joined, or <c>none</c> when no entry carries the bit.
        /// Appended to the <c>warp-locked</c> refusal LOG line (never to the response msg,
        /// whose token the harness maps verbatim) so the next occurrence names who holds
        /// TIMEWARP. <c>none</c> while the gate still refused is itself a finding:
        /// <c>InputLockManager.lockMask</c> is a public field a caller can set without a
        /// <c>lockStack</c> entry. Null and empty keys are skipped rather than printed as
        /// blanks.
        /// </summary>
        internal static string FormatTimeWarpLockHolders(
            IEnumerable<KeyValuePair<string, ulong>> lockStack, ulong timeWarpMask)
        {
            var holders = new List<string>();
            if (lockStack != null && timeWarpMask != 0UL)
            {
                foreach (KeyValuePair<string, ulong> entry in lockStack)
                {
                    if (string.IsNullOrEmpty(entry.Key)) continue;
                    if ((entry.Value & timeWarpMask) == 0UL) continue;
                    holders.Add(entry.Key);
                }
            }
            if (holders.Count == 0) return "none";
            holders.Sort(StringComparer.Ordinal);
            return string.Join(",", holders.ToArray());
        }

        /// <summary>
        /// True once the clock has reached (or passed) the target within tolerance. The
        /// latch is ONE-SIDED for <c>TestCommandTimeJump.DecideJumpCompletion</c>'s
        /// reason verbatim: the clock keeps advancing while warp winds down, so a
        /// two-sided window would go false the instant it overshot and never re-satisfy.
        /// </summary>
        internal static bool HasReached(double currentUT, double targetUT, double toleranceSeconds)
            => WarpLadder.HasReached(currentUT, targetUT, toleranceSeconds);

        /// <summary>
        /// The index of the BOTTOM rung: the lowest index above 0 whose rate is above 1x, or
        /// -1 when the ladder has none (missing, empty, or only 1x). It is a property of the
        /// whole ladder handed in, not of the ceiling or the cap: a ceiling or cap that rules
        /// the rung out leaves nothing above 1x to select anyway.
        /// </summary>
        internal static int BottomRungIndex(IList<float> warpRates)
            => WarpLadder.BottomRungIndex(warpRates);

        /// <summary>
        /// The minimum REAL seconds rung <paramref name="index"/> must be able to run for while
        /// the warp is on <paramref name="currentIndex"/>: <see cref="BottomRungMinRealSeconds"/>
        /// on the bottom rung, <see cref="HoldMinRealSeconds"/> on a rung at or below the current
        /// one, otherwise <see cref="MinRealSecondsAtRate"/>.
        /// </summary>
        internal static double MinRealSecondsForRung(int index, int bottomRungIndex, int currentIndex)
            => WarpLadder.MinRealSecondsForRung(index, bottomRungIndex, currentIndex,
                MinRealSecondsAtRate, HoldMinRealSeconds, BottomRungMinRealSeconds);

        /// <summary>
        /// Whether the applier requests <paramref name="desiredIndex"/> with stock's INSTANT
        /// rate change rather than its eased ramp: always for 1x (as before) and for every
        /// DOWNSHIFT (a rung below the one stock is at). An eased downshift keeps the clock
        /// running near the higher rate for the length of the ramp (CN-3's 5x stretch read
        /// 9.9x), which is exactly the span the ladder stepped down to avoid. Upshifts keep
        /// stock's ramp.
        /// </summary>
        internal static bool ShouldSetRateInstantly(int desiredIndex, int currentIndex)
            => WarpLadder.ShouldSetRateInstantly(desiredIndex, currentIndex);

        /// <summary>
        /// Whether the applier asks for no rung this frame: a rewatch countdown blocks the warp
        /// raise. A clock still above 1x stays the ladder's (its down-steps go on) until the
        /// rewatch drops it.
        /// </summary>
        internal static bool YieldsToRewatchCountdown(bool rewatchBlocksWarpRaise, int currentIndex)
            => rewatchBlocksWarpRaise && currentIndex <= 0;

        /// <summary>How long (wall seconds, per warp) an auto-ladder warp waits at 1x for a ship
        /// on the ground to come to rest. A rover settles on its suspension within seconds of
        /// the unpack; one still moving after this is driving, and gets the physics ladder it
        /// always got.</summary>
        internal const double GroundRestMaxWaitSeconds = 15.0;

        /// <summary>How long (wall seconds) after its last ground contact a ship still counts as
        /// on the ground: a settling rover hops, a launched ship leaves for good.</summary>
        internal const double GroundContactGraceSeconds = 1.0;

        /// <summary>
        /// Whether the applier asks for no rung this frame because the ship is still moving on
        /// the ground. Stock (decompiled <c>TimeWarp.Update</c>, KSP 1.12.5) keeps a landed ship
        /// in physics warp while its surface speed squared is over <c>GThreshold</c> (0.1) and
        /// puts it back on rails below that, so physics mode at 1x on the ground means "not at
        /// rest yet". A rung asked for then is 4x physics, not rails: on a rover still swaying
        /// after its load it broke the wheels within a second (todo
        /// LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD), and it holds the whole span at 4x.
        /// <paramref name="ladder"/> <c>phys</c> asked for physics warp and never waits; a
        /// kerbal on foot has no suspension to settle.
        /// </summary>
        internal static bool ShouldWaitForGroundRest(
            WarpLadderMode ladder, bool stockInPhysicsWarp, int currentIndex, int desiredIndex,
            bool isEva, double secondsSinceGroundContact, double waitedSeconds)
            => ladder == WarpLadderMode.Auto
               && stockInPhysicsWarp
               && currentIndex <= 0
               && desiredIndex > 0
               && !isEva
               && secondsSinceGroundContact <= GroundContactGraceSeconds
               && waitedSeconds < GroundRestMaxWaitSeconds;

        /// <summary>
        /// Select the rails rate INDEX to request this frame.
        ///
        /// <para>Highest index <c>i</c> in <c>[0, maxAllowedIndex]</c> such that
        /// <c>warpRates[i]</c> is within the optional cap AND at least
        /// <see cref="MinRealSecondsForRung"/> real seconds of running remain at that rate
        /// (<c>warpRates[i] * margin &lt;= remainingSeconds</c>). Index 0
        /// (1x) is the floor and is returned when nothing qualifies, when the ladder is
        /// missing, or when the target is already reached
        /// (<c>remainingSeconds &lt;= 0</c>).</para>
        ///
        /// <para><paramref name="maxAllowedIndex"/> is the ceiling the caller read from
        /// stock (<c>TimeWarp.GetMaxRateForAltitude</c>, lifted for a landed vessel and
        /// for no-active-vessel); it is clamped into the ladder's own bounds here so a
        /// stale or out-of-range ceiling can never index past the array.
        /// <paramref name="maxRateCap"/> at or below <see cref="UncappedMaxRate"/> means
        /// uncapped. <paramref name="currentIndex"/> is the rung stock is on now (read back, so a
        /// rung stock clamped away is entered again only with the full entry margin); 0, the
        /// default, is a warp that has not started climbing.</para>
        /// </summary>
        internal static int SelectRateIndex(
            double remainingSeconds, IList<float> warpRates, int maxAllowedIndex, double maxRateCap,
            int currentIndex = 0)
        {
            // The 1x wait never leaves rung 0, whatever a ladder holds above it: its
            // lock-free admission (OneXWaitIgnoresTimeWarpLock) relies on that.
            if (OneXWaitIgnoresTimeWarpLock(maxRateCap)) return 0;
            // The shared ladder (WarpLadder, also the Mission Rewatch jump's) with this verb's
            // margins. It clamps only the ceiling's upper end: a negative ceiling runs its
            // descending loop zero times and answers 0, the answer a lower clamp would give.
            return WarpLadder.SelectRateIndex(remainingSeconds, warpRates, maxAllowedIndex,
                maxRateCap > UncappedMaxRate ? maxRateCap : 0.0, currentIndex,
                MinRealSecondsAtRate, HoldMinRealSeconds, BottomRungMinRealSeconds);
        }

        /// <summary>
        /// Decide the two-phase WarpToUT completion. Complete only when ALL THREE hold:
        /// the clock reached the target, warp is back at rate index 0, and the settle
        /// window drained. Requiring rate 0 in the SUCCESS condition (not merely in the
        /// applier's cleanup) is what makes "never leave the game warped" observable
        /// rather than assumed - an OK terminal is proof the rate came down. The budget
        /// expiry bounds a span the clamps make unreachable; the applier forces rate 0
        /// on that path too.
        /// </summary>
        internal static WarpCompletionDecision DecideWarpCompletion(
            double elapsedSeconds, double currentUT, double targetUT, double toleranceSeconds,
            int currentRateIndex, int settleFramesRemaining, double budgetSeconds)
        {
            if (HasReached(currentUT, targetUT, toleranceSeconds)
                && currentRateIndex <= 0
                && settleFramesRemaining <= 0)
                return WarpCompletionDecision.CompleteOk;
            if (elapsedSeconds >= budgetSeconds)
                return WarpCompletionDecision.WarpTimeout;
            return WarpCompletionDecision.StillWaiting;
        }

        /// <summary>
        /// Terminal completion payload. <c>ut</c> = the reached UT, <c>target</c> = the
        /// captured target, <c>delta</c> = <c>target - startUT</c> (the span actually
        /// simulated), <c>maxRate</c> = the highest rate the warp actually ran at (1 when
        /// every request was clamped to 1x, which is how a reader tells a real warp from
        /// a real-time wait). All InvariantCulture round-trip ("R") so no locale comma can
        /// leak into a UT.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildCompletePayload(
            double reachedUT, double targetUT, double startUT, double maxObservedRate)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("ut", reachedUT.ToString("R", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("target", targetUT.ToString("R", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("delta", (targetUT - startUT).ToString("R", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("maxRate", maxObservedRate.ToString("R", CultureInfo.InvariantCulture)),
            };
    }
}
