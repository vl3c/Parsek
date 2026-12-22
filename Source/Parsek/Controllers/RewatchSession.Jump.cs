using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The last jump's outcome, for the seam's poll and its status.</summary>
    internal enum RewatchJumpOutcome
    {
        None,
        Running,
        Arrived,
        Cancelled,
    }

    /// <summary>
    /// The jump to a mission moment (docs/dev/design-mission-rewatch.md 13): a press on a Profile
    /// row's `&gt;` (or the seam) queues a <see cref="RewatchJumpRequest"/>; the session's Update
    /// starts it and drives a real rails warp on <see cref="RewatchJumpDrive"/>, slowing across
    /// every chain seam of the mission, 1x at the row's UT minus its lead. The far watch follows
    /// the mission throughout as it does under the player's own warp; the jump adds no save write.
    /// </summary>
    internal static partial class RewatchSession
    {
        // A press waiting for the next Update (never started inside the GUI draw).
        private static bool jumpPending;
        private static RewatchJumpRequest jumpPendingRequest;
        private static string jumpPendingCancel;

        // The running jump.
        private static bool jumpRunning;
        private static RewatchJumpRequest jumpRequest;
        private static double jumpFromUT = double.NaN;
        private static float jumpStartReal;
        private static int jumpLastApplied = -1;
        private static int jumpLastRequested = -1;
        // The rate moved without the player since the last request: the rung is asked once more.
        private static bool jumpReaskPending;
        // Real seconds of the last request or of the last rate move the drive saw (NaN: none).
        private static double jumpLastRateEventReal = double.NaN;
        // The stock warp control the player used since the last tick (null: none).
        private static string jumpPlayerWarpControl;
        private static double jumpMaxRate = 1.0;
        // Ladder requests of this jump the watch warp cap held below the rung the jump wanted.
        private static int jumpCapHeld;
        private static readonly List<double> jumpSeams = new List<double>();
        private static double jumpCurrentSeam = double.NaN;
        private static int jumpSeamsCrossed;
        private static int jumpCount;

        // The last jump's outcome (the seam's poll and status).
        private static RewatchJumpOutcome lastJumpOutcome = RewatchJumpOutcome.None;
        private static double lastJumpErrorSeconds = double.NaN;
        private static double lastJumpArrivedUT = double.NaN;
        private static string lastJumpCancelReason;

        /// <summary>Test seam: a stock warp key went down this frame (null = the game's keys).</summary>
        internal static Func<bool> WarpKeyPressedForTesting;
        /// <summary>Test seam: stock's rails rate ladder (null = the game's).</summary>
        internal static Func<IList<float>> WarpRatesForTesting;
        /// <summary>Test seam: a rate request (index, instant), which also moves the test's warp (null = the game's).</summary>
        internal static Action<int, bool> SetWarpRateForTesting;
        /// <summary>Test seam: cancels a running stock warp-to and answers whether one ran (null = the game's).</summary>
        internal static Func<bool> CancelAutoWarpForTesting;
        /// <summary>Test seam: the screen message of a jump start (null = the game's).</summary>
        internal static Action<string> JumpMessageForTesting;
        /// <summary>Test seam: the chain seams of the rewatched mission (null = read from the committed recordings).</summary>
        internal static Func<IList<double>> JumpSeamsForTesting;
        /// <summary>Test seam: the recording the far watch follows (null = the flight's).</summary>
        internal static Func<string> WatchedRecordingIdForTesting;

        internal static bool IsJumpPending => jumpPending;
        internal static RewatchJumpRequest RunningJump => jumpRequest;
        internal static RewatchJumpOutcome LastJumpOutcome => lastJumpOutcome;
        internal static double LastJumpErrorSeconds => lastJumpErrorSeconds;
        internal static double LastJumpArrivedUT => lastJumpArrivedUT;
        internal static string LastJumpCancelReason => lastJumpCancelReason;
        internal static double LastJumpMaxRate => jumpMaxRate;
        internal static double LastJumpFromUT => jumpFromUT;
        internal static int LastJumpSeamsCrossed => jumpSeamsCrossed;
        internal static int JumpCount => jumpCount;
        /// <summary>A jump is running (started, not yet arrived or cancelled).</summary>
        internal static bool IsJumpRunning => jumpRunning;
        /// <summary>A stop (the `x`) waits for the next Update.</summary>
        internal static bool IsJumpCancelPending => jumpPendingCancel != null;

        /// <summary>Stock's current warp rate, through the session's own read.</summary>
        internal static float CurrentWarpRate
        {
            get
            {
                ReadWarp(out int _, out float rate);
                return rate;
            }
        }

        /// <summary>Stock's current warp rate index (0 is 1x), through the session's own read.</summary>
        internal static int CurrentWarpRateIndex
        {
            get
            {
                ReadWarp(out int rateIndex, out float _);
                return rateIndex;
            }
        }

        /// <summary>
        /// The player used one of stock's warp controls (<c>RewatchJumpWarpControlPatch</c>: the
        /// warp gauge's buttons, a "Warp to", the alarm app's warp): the running jump stops at
        /// its next tick and leaves the rate to the player. Ignored while no jump runs.
        /// </summary>
        internal static void NotePlayerWarpControl(string source)
        {
            if (!jumpRunning)
                return;
            jumpPlayerWarpControl = string.IsNullOrEmpty(source) ? "unknown" : source;
            ParsekLog.Verbose(Tag, "Jump: the player used a stock warp control source=" + jumpPlayerWarpControl);
        }

        /// <summary>Reads and clears the warp control the player used since the last tick (null: none).</summary>
        private static string ConsumePlayerWarpControl()
        {
            string source = jumpPlayerWarpControl;
            jumpPlayerWarpControl = null;
            return source;
        }

        private static void InstallJumpHooks()
        {
            RewatchHooks.InstallJump(ReadJumpFacts, RequestJump, RequestCancelJump);
            RewatchHooks.InstallJumpFollow(IsJumpFollowWarpExempt, () => followActive);
        }

        /// <summary>The Profile window's facts for a tree: only the rewatched mission's window shows the cells.</summary>
        internal static RewatchJumpFacts ReadJumpFacts(string treeId)
        {
            var facts = new RewatchJumpFacts();
            if (!IsWatchingMission(treeId))
                return facts;
            facts.InVisit = true;
            // A next-ship countdown or its hand-over offers no jump (design 14, S10).
            facts.Watching = state == RewatchState.Watching && !restoreQueued && !pendingLeave
                && nextShipPhase == RewatchNextShipPhase.None;
            facts.NowUT = NowUT();
            facts.Running = jumpRunning || jumpPending;
            // A queued press (a retarget included) is the target the cells show.
            facts.TargetRowKey = jumpPending ? jumpPendingRequest.RowKey : (jumpRunning ? jumpRequest.RowKey : null);
            facts.WatchedRecordingId = ReadWatchedRecordingId();
            return facts;
        }

        /// <summary>
        /// A jump press (the Profile row's `&gt;`, the seam): checked now (Watching, the target
        /// ahead of the clock), started from the next Update. A press while a jump runs retargets
        /// it. Null when queued, else the refusal token.
        /// </summary>
        internal static string RequestJump(RewatchJumpRequest request)
        {
            double now = NowUT();
            string refusal = restoreQueued || pendingLeave || nextShipPhase != RewatchNextShipPhase.None
                ? RewatchJumpDrive.RefusedNotWatching
                : RewatchJumpDrive.ValidateRequest(state, now, request);
            if (refusal != null)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "Jump refused reason={0} row={1} targetUT={2} now={3} state={4} source={5}",
                    refusal, request.RowKey ?? "(ut)", RewatchJumpDrive.FormatUT(request.TargetUT),
                    RewatchJumpDrive.FormatUT(now), state, request.Source ?? "(none)"));
                return refusal;
            }
            jumpPending = true;
            jumpPendingRequest = request;
            jumpPendingCancel = null;
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump requested row={0} label=\"{1}\" targetUT={2} rowUT={3} lead={4} source={5}{6}: starts from the next update",
                request.RowKey ?? "(ut)", request.Label ?? "", RewatchJumpDrive.FormatUT(request.TargetUT),
                RewatchJumpDrive.FormatUT(request.RowUT), request.LeadSeconds.ToString("0.#", ic),
                request.Source ?? "(none)", jumpRunning ? " (retargets the running jump)" : ""));
            return null;
        }

        /// <summary>Stop the running jump from the next Update (the target row's `x`).</summary>
        internal static void RequestCancelJump(string why)
        {
            if (!jumpRunning && !jumpPending)
                return;
            jumpPendingCancel = string.IsNullOrEmpty(why) ? "player" : why;
            ParsekLog.Verbose(Tag, "Jump cancel requested reason=" + jumpPendingCancel);
        }

        /// <summary>One Update of the jump (from <see cref="Tick"/>): a queued press, a queued cancel, then the drive.</summary>
        private static void TickJump()
        {
            if (jumpPendingCancel != null)
            {
                string why = jumpPendingCancel;
                jumpPendingCancel = null;
                jumpPending = false;
                if (jumpRunning)
                    EndJumpCancelled(why);
                else
                {
                    // A press still queued is dropped before it starts; a follow an earlier jump
                    // left running stops with it.
                    lastJumpCancelReason = why;
                    ParsekLog.Info(Tag, "Jump cancelled before it started reason=" + why);
                    DropJumpFollow("jump-cancelled-" + why);
                }
                return;
            }
            if (jumpPending)
            {
                jumpPending = false;
                StartJump(jumpPendingRequest);
            }
            if (jumpRunning && !JumpFollowHoldsDrive())
                DriveJump();
            // The follow outlives the drive: after the arrival it waits for the row's line.
            TickJumpFollow();
        }

        private static void StartJump(RewatchJumpRequest request)
        {
            double now = NowUT();
            string refusal = RewatchJumpDrive.ValidateRequest(state, now, request);
            if (refusal != null)
            {
                ParsekLog.Info(Tag, "Jump not started reason=" + refusal + " row=" + (request.RowKey ?? "(ut)"));
                if (jumpRunning)
                    EndJumpCancelled("retarget-" + refusal);
                return;
            }
            bool retarget = jumpRunning;
            jumpRunning = true;
            jumpRequest = request;
            jumpCount++;
            if (!retarget)
            {
                jumpFromUT = now;
                jumpStartReal = RealNow();
                jumpMaxRate = 1.0;
                jumpSeamsCrossed = 0;
                jumpCapHeld = 0;
                jumpLastApplied = -1;
                jumpLastRequested = -1;
                jumpReaskPending = false;
                jumpLastRateEventReal = double.NaN;
            }
            jumpPlayerWarpControl = null;
            CancelStockAutoWarp(retarget);
            jumpCurrentSeam = double.NaN;
            jumpSeams.Clear();
            IList<double> seams = JumpSeamsForTesting != null ? JumpSeamsForTesting() : CollectChainSeams(missionTreeId);
            if (seams != null)
                for (int i = 0; i < seams.Count; i++)
                    if (seams[i] > now && seams[i] < request.TargetUT)
                        jumpSeams.Add(seams[i]);
            lastJumpOutcome = RewatchJumpOutcome.Running;
            lastJumpErrorSeconds = double.NaN;
            lastJumpArrivedUT = double.NaN;
            lastJumpCancelReason = null;
            ApplyRailsModeForJump();
            string clock = RewatchDecisions.FormatMissionClock(request.RowUT - rootStartUT, ReadSecsPerDay(),
                ReadDaysPerYear());
            string message = RewatchJumpDrive.FormatStartMessage(request.Label, request.Body, clock);
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump {0} row={1} label=\"{2}\" body={3} targetUT={4} fromUT={5} rowUT={6} lead={7} spanS={8} seams={9} watched={10} source={11}",
                retarget ? "retarget" : "start", request.RowKey ?? "(ut)", request.Label ?? "", request.Body ?? "(none)",
                RewatchJumpDrive.FormatUT(request.TargetUT), RewatchJumpDrive.FormatUT(now),
                RewatchJumpDrive.FormatUT(request.RowUT), request.LeadSeconds.ToString("0.#", ic),
                (request.TargetUT - now).ToString("F0", ic), jumpSeams.Count, ReadWatchedRecordingId() ?? "(none)",
                request.Source ?? "(none)"));
            if (JumpMessageForTesting != null)
                JumpMessageForTesting(message);
            else
                ParsekLog.ScreenMessage(message, 5f);
            BeginJumpFollow(request);
        }

        private static void DriveJump()
        {
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            double now = NowUT();
            double seam = RewatchJumpDrive.NextSeamUT(jumpSeams, now, jumpRequest.TargetUT);
            if (!double.IsNaN(jumpCurrentSeam) && (double.IsNaN(seam) || seam > jumpCurrentSeam))
            {
                jumpSeamsCrossed++;
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Jump seam crossed seamUT={0} now={1} rate={2} crossed={3} watched={4}",
                    RewatchJumpDrive.FormatUT(jumpCurrentSeam), RewatchJumpDrive.FormatUT(now),
                    rate.ToString("0.##", ic), jumpSeamsCrossed, ReadWatchedRecordingId() ?? "(none)"));
            }
            jumpCurrentSeam = seam;
            string control = ConsumePlayerWarpControl();
            var inputs = new RewatchJumpTickInputs
            {
                Watching = state == RewatchState.Watching && !restoreQueued && !pendingLeave,
                StateName = state.ToString(),
                Paused = ReadPaused(),
                WarpKeyPressed = ReadWarpKeyPressed(),
                PlayerWarpControl = control != null,
                CurrentRateIndex = rateIndex,
                CurrentRate = rate,
                LastAppliedIndex = jumpLastApplied,
                LastRequestedIndex = jumpLastRequested,
                ReaskPending = jumpReaskPending,
                RealNow = RealNow(),
                LastRateEventReal = jumpLastRateEventReal,
                NowUT = now,
                TargetUT = jumpRequest.TargetUT,
                SeamUT = seam,
                Rates = ReadWarpRates(),
                LowMode = ReadLowWarpMode(),
                TickRealS = ReadFrameBoundRealS(),
                CapSecondsAhead = ReadWatchWarpCapSecondsAhead(),
            };
            inputs.CapAhead = !double.IsNaN(inputs.CapSecondsAhead);
            inputs.CeilingIndex = RewatchJumpDrive.CeilingIndexFor(inputs.Rates);
            RewatchJumpTickResult result = RewatchJumpDrive.DecideTick(inputs);
            if (result.Moved)
            {
                // Stock's limits, an alarm or another Parsek step moved the rate: the jump plans
                // from the rate there is and asks its rung once more after a quiet second.
                ParsekLog.InfoRateLimited(Tag, "jump-rate-moved-" + jumpLastApplied.ToString(ic) + "-" + rateIndex.ToString(ic),
                    string.Format(ic,
                        "Jump rate moved without the player from={0} to={1} rate={2} remainingS={3} ut={4}: the jump plans from it",
                        jumpLastApplied, rateIndex, rate.ToString("0.##", ic), (jumpRequest.TargetUT - now).ToString("F1", ic),
                        RewatchJumpDrive.FormatUT(now)), 5.0);
                jumpLastApplied = rateIndex;
                jumpReaskPending = true;
                jumpLastRateEventReal = inputs.RealNow;
            }
            switch (result.Step)
            {
                case RewatchJumpStep.Cancel:
                    if (result.Reason == RewatchJumpDrive.CancelWarpControl)
                        ParsekLog.Info(Tag, "Jump: stopped by the player's stock warp control source=" + control);
                    EndJumpCancelled(result.Reason);
                    return;
                case RewatchJumpStep.Paused:
                    ParsekLog.VerboseRateLimited(Tag, "jump-paused", "Jump: the game is paused; the jump waits", 2.0);
                    return;
                case RewatchJumpStep.Arrived:
                    EndJumpArrived(now);
                    return;
                case RewatchJumpStep.RailsMode:
                    ParsekLog.VerboseRateLimited(Tag, "jump-rails-mode",
                        "Jump: stock is in physics warp at 1x; switching to rails before the ladder", 2.0);
                    ApplyRailsModeForJump();
                    return;
                case RewatchJumpStep.SetRate:
                {
                    SetWarpRate(result.RateIndex, result.Instant);
                    int applied;
                    float appliedRate;
                    ReadWarp(out applied, out appliedRate);
                    jumpLastRequested = result.RateIndex;
                    jumpLastApplied = applied;
                    jumpReaskPending = false;
                    jumpLastRateEventReal = inputs.RealNow;
                    NoteJumpCapHeld(inputs, result.RateIndex);
                    // The rung's own rate: stock eases an upshift, so the live rate lags the rung.
                    float rungRate = inputs.Rates != null && applied >= 0 && applied < inputs.Rates.Count
                        ? inputs.Rates[applied] : appliedRate;
                    if (rungRate > jumpMaxRate)
                        jumpMaxRate = rungRate;
                    if (applied < result.RateIndex)
                        ParsekLog.Verbose(Tag, string.Format(ic,
                            "Jump ladder granted lower requested={0} applied={1}: kept until the plan changes",
                            result.RateIndex, applied));
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "Jump ladder requested={0} applied={1} rate={2} instant={3} remainingS={4} seamUT={5} ut={6} capInS={7}",
                        result.RateIndex, applied, appliedRate.ToString("0.##", ic), result.Instant ? "true" : "false",
                        (jumpRequest.TargetUT - now).ToString("F1", ic),
                        double.IsNaN(seam) ? "none" : RewatchJumpDrive.FormatUT(seam), RewatchJumpDrive.FormatUT(now),
                        !inputs.CapAhead ? "none" : inputs.CapSecondsAhead.ToString("F1", ic)));
                    return;
                }
                default:
                    if (result.Reason != null)
                        ParsekLog.VerboseRateLimited(Tag, "jump-hold-" + result.Reason, string.Format(ic,
                            "Jump holds rateIndex={0} rate={1} reason={2} lastRequested={3} remainingS={4}",
                            rateIndex, rate.ToString("0.##", ic), result.Reason, jumpLastRequested,
                            (jumpRequest.TargetUT - now).ToString("F1", ic)), 2.0);
                    return;
            }
        }

        private static void EndJumpArrived(double now)
        {
            jumpRunning = false;
            lastJumpOutcome = RewatchJumpOutcome.Arrived;
            lastJumpArrivedUT = now;
            lastJumpErrorSeconds = now - jumpRequest.TargetUT;
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump arrived row={0} ut={1} targetUT={2} errS={3} maxRate={4} seams={5} realS={6} watched={7} capHeld={8}",
                jumpRequest.RowKey ?? "(ut)", RewatchJumpDrive.FormatUT(now), RewatchJumpDrive.FormatUT(jumpRequest.TargetUT),
                lastJumpErrorSeconds.ToString("0.00", ic), jumpMaxRate.ToString("0.##", ic), jumpSeamsCrossed,
                (RealNow() - jumpStartReal).ToString("F1", ic), ReadWatchedRecordingId() ?? "(none)", jumpCapHeld));
        }

        private static void EndJumpCancelled(string reason)
        {
            jumpRunning = false;
            lastJumpOutcome = RewatchJumpOutcome.Cancelled;
            lastJumpCancelReason = reason;
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            bool keep = RewatchJumpDrive.CancelKeepsRate(reason);
            if (!keep && rateIndex > 0)
                SetWarpRate(0, true);
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump cancelled reason={0} row={1} ut={2} targetUT={3} rateIndex={4}: {5}",
                reason ?? "(none)", jumpRequest.RowKey ?? "(ut)", RewatchJumpDrive.FormatUT(NowUT()),
                RewatchJumpDrive.FormatUT(jumpRequest.TargetUT), rateIndex,
                keep ? "the rate stays where it is (the player's)" : rateIndex > 0 ? "time warp back to 1x" : "already at 1x"));
            DropJumpFollow("jump-cancelled-" + (reason ?? "none"));
        }

        /// <summary>The jump state leaves with the visit.</summary>
        private static void ClearJump()
        {
            jumpPending = false;
            jumpPendingRequest = default(RewatchJumpRequest);
            jumpPendingCancel = null;
            jumpRunning = false;
            jumpRequest = default(RewatchJumpRequest);
            jumpFromUT = double.NaN;
            jumpStartReal = 0f;
            jumpLastApplied = -1;
            jumpLastRequested = -1;
            jumpReaskPending = false;
            jumpLastRateEventReal = double.NaN;
            jumpPlayerWarpControl = null;
            jumpMaxRate = 1.0;
            jumpCapHeld = 0;
            jumpSeams.Clear();
            jumpCurrentSeam = double.NaN;
            jumpSeamsCrossed = 0;
            lastJumpOutcome = RewatchJumpOutcome.None;
            lastJumpErrorSeconds = double.NaN;
            lastJumpArrivedUT = double.NaN;
            lastJumpCancelReason = null;
            ClearJumpFollow();
        }

        private static void ResetJumpTestSeams()
        {
            ResetJumpFollowTestSeams();
            WarpKeyPressedForTesting = null;
            WarpRatesForTesting = null;
            SetWarpRateForTesting = null;
            CancelAutoWarpForTesting = null;
            LowWarpModeForTesting = null;
            JumpMessageForTesting = null;
            JumpSeamsForTesting = null;
            WatchedRecordingIdForTesting = null;
            jumpCount = 0;
        }

        /// <summary>
        /// The chain seams of the rewatched mission: the end of every non-debris recording of its
        /// tree, where the far watch hands over to the next piece (a superset of the followed
        /// line's seams: slowing at another vessel's seam costs a second, never the watch).
        /// </summary>
        internal static List<double> CollectChainSeams(string treeId)
        {
            var seams = new List<double>();
            if (string.IsNullOrEmpty(treeId))
                return seams;
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            for (int i = 0; ers != null && i < ers.Count; i++)
            {
                Recording r = ers[i];
                if (r == null || r.IsDebris || !string.Equals(r.TreeId, treeId, StringComparison.Ordinal))
                    continue;
                double end = r.EndUT;
                if (!double.IsNaN(end) && !double.IsInfinity(end) && !seams.Contains(end))
                    seams.Add(end);
            }
            seams.Sort();
            return seams;
        }

        private static double NowUT()
        {
            return UniversalTimeForTesting != null ? UniversalTimeForTesting() : ReadUniversalTimeCore();
        }

        private static string ReadWatchedRecordingId()
        {
            if (WatchedRecordingIdForTesting != null)
                return WatchedRecordingIdForTesting();
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.FarWatch != null ? flight.FarWatch.FollowedRecordingId : null;
        }

        private static bool ReadWarpKeyPressed()
        {
            return WarpKeyPressedForTesting != null ? WarpKeyPressedForTesting() : ReadWarpKeyPressedCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadWarpKeyPressedCore()
        {
            try
            {
                return GameSettings.TIME_WARP_INCREASE.GetKeyDown(true) || GameSettings.TIME_WARP_DECREASE.GetKeyDown(true)
                    || GameSettings.TIME_WARP_STOP.GetKeyDown(true);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static Func<bool> LowWarpModeForTesting;

        private static bool ReadLowWarpMode()
        {
            return LowWarpModeForTesting != null ? LowWarpModeForTesting() : ReadLowWarpModeCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadLowWarpModeCore()
        {
            try
            {
                TimeWarp tw = TimeWarp.fetch;
                return tw != null && tw.Mode == TimeWarp.Modes.LOW;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Counts a ladder request the watch warp cap held below the rung the jump wanted
        /// (design-far-watch.md 8.6); the first of a jump is logged.
        /// </summary>
        private static void NoteJumpCapHeld(RewatchJumpTickInputs inputs, int requested)
        {
            if (!inputs.CapAhead)
                return;
            int uncapped = RewatchJumpDrive.SelectRateIndex(inputs.NowUT, inputs.TargetUT, inputs.SeamUT,
                inputs.Rates, inputs.CeilingIndex, inputs.TickRealS);
            if (requested >= uncapped)
                return;
            jumpCapHeld++;
            if (jumpCapHeld == 1)
                ParsekLog.Info(Tag, string.Format(ic,
                    "Jump held by the watch warp cap requested={0} wanted={1} capInS={2} ut={3} watched={4}",
                    requested, uncapped, inputs.CapSecondsAhead.ToString("F1", ic), RewatchJumpDrive.FormatUT(inputs.NowUT),
                    ReadWatchedRecordingId() ?? "(none)"));
        }

        /// <summary>
        /// Game seconds until the watched ghost's next stretch under the watch warp cap (0 inside
        /// one), NaN when none is ahead or nothing is watched (design-far-watch.md 8.6).
        /// </summary>
        private static double ReadWatchWarpCapSecondsAhead()
        {
            return WarpRatesForTesting != null ? double.NaN : ReadWatchWarpCapSecondsAheadCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadWatchWarpCapSecondsAheadCore()
        {
            try
            {
                return ParsekFlight.Instance != null
                    ? ParsekFlight.Instance.WatchWarpCapSecondsAhead()
                    : double.NaN;
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        private static IList<float> ReadWarpRates()
        {
            return WarpRatesForTesting != null ? WarpRatesForTesting() : ReadWarpRatesCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<float> ReadWarpRatesCore()
        {
            try
            {
                TimeWarp tw = TimeWarp.fetch;
                return tw != null ? tw.warpRates : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Ends a running stock warp-to (the map's Warp Here, a maneuver node's or an alarm's
        /// warp) before the jump drives the rate, as stock's own gauge buttons do
        /// (decompiled <c>UITimeWarpController.ClickTimewarpN</c>: <c>CancelAutoWarp()</c> then
        /// <c>SetRate</c>). Left running, stock's <c>autoWarpTo</c> coroutine re-raises the rate
        /// every physics tick while it sits below its own pick (TimeWarp.cs 2258, 2286, 2323),
        /// so the jump's slowdown would never hold. <c>CancelAutoWarp</c> (TimeWarp.cs 2187)
        /// acts only while <c>autoWarpEngaged</c> and, with no rate argument, leaves the rate.
        /// </summary>
        private static void CancelStockAutoWarp(bool retarget)
        {
            bool cancelled = CancelAutoWarpForTesting != null ? CancelAutoWarpForTesting() : CancelStockAutoWarpCore();
            if (cancelled)
                ParsekLog.Info(Tag, "Jump: cancelled a running stock warp-to at the jump's "
                    + (retarget ? "retarget" : "start") + " ut=" + NowUT().ToString("F1", ic));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CancelStockAutoWarpCore()
        {
            try
            {
                TimeWarp warp = TimeWarp.fetch;
                return warp != null && warp.CancelAutoWarp();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "jump-cancelautowarp-threw", "Jump: time warp CancelAutoWarp threw "
                    + ex.GetType().Name + ": " + ex.Message, 5.0);
                return false;
            }
        }

        private static void SetWarpRate(int index, bool instant)
        {
            if (SetWarpRateForTesting != null)
            {
                SetWarpRateForTesting(index, instant);
                return;
            }
            SetWarpRateCore(index, instant);
        }

        /// <summary>
        /// A rate change with no stock rate message (the end approach, design 11.21; the
        /// 3-argument form the far watch and the Ending's drop use): instant, or stock's eased
        /// change. The test seam receives the instant flag.
        /// </summary>
        private static void SetWarpRateSilent(int index, bool instant)
        {
            if (SetWarpRateForTesting != null)
            {
                SetWarpRateForTesting(index, instant);
                return;
            }
            SetWarpRateSilentCore(index, instant);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetWarpRateSilentCore(int index, bool instant)
        {
            try
            {
                TimeWarp.SetRate(index, instant, false);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "end-approach-setrate-threw", "End approach: time warp SetRate("
                    + index.ToString(ic) + ", silent) threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetWarpRateCore(int index, bool instant)
        {
            try
            {
                // Silent (no stock rate message): every step of a rewatch slowdown is Parsek's own.
                TimeWarp.SetRate(index, instant, false);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "jump-setrate-threw", "Jump: time warp SetRate(" + index.ToString(ic)
                    + ") threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyRailsModeForJump()
        {
            if (SetWarpRateForTesting != null)
                return;
            try
            {
                ParsekFlight flight = ParsekFlight.Instance;
                if (flight != null && flight.FarWatch != null)
                    flight.FarWatch.ApplyRailsWarpMode("rewatch-jump");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Jump: the rails warp mode step threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadSecsPerDay()
        {
            try
            {
                return ParsekTimeFormat.SecsPerDay;
            }
            catch (Exception)
            {
                return 21600;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadDaysPerYear()
        {
            try
            {
                return ParsekTimeFormat.DaysPerYear;
            }
            catch (Exception)
            {
                return 426;
            }
        }
    }
}
