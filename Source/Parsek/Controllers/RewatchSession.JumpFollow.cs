using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The jump's follow (docs/dev/design-mission-rewatch.md 13.9; owner, 2026-12-11: "when
    /// we warp to a Profile event we follow that specific vessel ghost branching at every
    /// separation point"): a jump to a Profile row watches the vessel the row belongs to. Through
    /// the warp the watch is on the row's separation lineage (<see cref="RewatchJumpFollow"/>): the
    /// vessel the row's vessel separates from until the split, then the row's side, at every
    /// split on the way; a jump started while another branch is watched moves the watch at once.
    /// The hand-over is the next-ship jump's (<c>WatchModeController.TransferRewatchToRecording</c>,
    /// the far-watch step <c>[</c> <c>]</c> use). The follow ends once the jump arrived with the
    /// row's line watched; a player's <c>[</c> <c>]</c>, the row's <c>1x</c>, any other stop of the
    /// jump, a plain-UT jump, a next-ship countdown and the visit leaving Watching drop it.
    /// </summary>
    internal static partial class RewatchSession
    {
        internal const string JumpFollowVia = "jump-follow";

        // Internal for the tests' reads only.
        internal static bool followActive;
        private static string followLineId;
        private static string followRowKey;
        // The watched line at the press, ridden to its dock or board into the row's lineage (or null).
        private static string followRideFromLineId;
        private static double followRowUT = double.NaN;
        private static List<RewatchMemberLine> followLines;
        private static string followAwaitRecordingId;
        private static float followAwaitStartReal;
        private static float followLastAttemptReal = float.NaN;
        private static string followFailRecordingId;
        private static int followFails;
        private static int followTransfers;
        internal static int followTransfersVisit;
        // A jump started on another branch: the warp waits for the first hand-over and the settle.
        private static bool followSettlePending;
        // Real seconds at 1x on the pick's line, counted while not paused (NaN until the switch took).
        private static double followSettleAccum = double.NaN;
        private static float followSettleLastReal = float.NaN;
        private static float followBeginReal;
        // The recordings the engine builds at any warp for the follow (the pick, the next split's side).
        private static string followExemptPick;
        private static string followExemptUpcoming;
        // A mission-end request held while the follow moves the camera (raised again if it stops short).
        private static bool followHeldEnd;
        // Real time the watch was first seen on an ended recording of the pick's line (NaN = it is not).
        private static float followEndedPieceSinceReal = float.NaN;

        /// <summary>Test seam: the follow's hand-over to a recording id; true when it took (null = the watch controller's).</summary>
        internal static Func<string, bool> JumpFollowTransferForTesting;

        /// <summary>A started (or retargeted) jump sets the follow to its row's line; a plain-UT jump drops it.</summary>
        private static void BeginJumpFollow(RewatchJumpRequest request)
        {
            if (string.IsNullOrEmpty(request.LineId))
            {
                DropJumpFollow("no-row-line");
                return;
            }
            string watched = ReadWatchedRecordingId();
            List<RewatchMemberLine> lines = ReadWatchedLineEnd(watched).MemberLines;
            // The press's own lines (WatchedFollowLine reads the follow's, which this call sets below).
            RewatchMemberLine watchedMember = RewatchJumpRows.FindMemberLine(lines, watched);
            string rideFrom = watchedMember != null ? watchedMember.LineId : null;
            RewatchFollowPick pick = RewatchJumpFollow.Resolve(lines, request.LineId, NowUT(), rideFrom, request.RowUT);
            if (!pick.Known)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "Jump follow none row={0} line={1} why={2} memberLines={3}: the watch stays on {4}",
                    request.RowKey ?? "(ut)", request.LineId, pick.Why ?? "(none)",
                    lines != null ? lines.Count : 0, watched ?? "(none)"));
                StopFollowAndReleaseHeldEnd();
                return;
            }
            followActive = true;
            followLineId = request.LineId;
            followRowKey = request.RowKey;
            followRideFromLineId = rideFrom;
            followRowUT = request.RowUT;
            followLines = lines;
            followAwaitRecordingId = null;
            followLastAttemptReal = float.NaN;
            followFailRecordingId = null;
            followFails = 0;
            followTransfers = 0;
            followEndedPieceSinceReal = float.NaN;
            List<RewatchMemberLine> path = RewatchJumpFollow.PathTo(lines, request.LineId);
            string watchedLine = WatchedFollowLine(watched);
            followSettlePending = RewatchJumpFollow.StartNeedsSettle(pick, watchedLine);
            followSettleAccum = double.NaN;
            followSettleLastReal = float.NaN;
            followBeginReal = RealNow();
            NoteFollowExempt(pick, watched);
            if (followSettlePending)
            {
                // Switch first at 1x (owner, 2026-12-11): the rate the drive or the player set goes
                // to 1x now, and the drive starts its ladder afresh after the settle.
                int rateIndex;
                float rate;
                ReadWarp(out rateIndex, out rate);
                if (rateIndex > 0)
                    SetWarpRate(0, true);
                jumpLastApplied = -1;
                jumpLastRequested = -1;
            }
            List<double> rideJoins;
            List<RewatchMemberLine> rideChain = RewatchJumpFollow.RideChain(lines, request.LineId, rideFrom, request.RowUT, out rideJoins);
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump follow start row={0} line={1} path={2} targetStartUT={3} now={4} watched={5} watchedLine={6} pick={7} pickLine={8} why={9} ride={11} rideFrom={12} joins={13} settle={10}",
                request.RowKey ?? "(ut)", request.LineId, FormatPath(path), FormatUTOrNone(pick.TargetStartUT),
                RewatchDecisions.FormatUT(NowUT()), watched ?? "(none)", watchedLine ?? "(none)",
                pick.RecordingId ?? "(none)", pick.LineId ?? "(none)", pick.Why ?? "(none)",
                followSettlePending
                    ? "switch-first-then-" + RewatchJumpFollow.StartSettleRealSeconds.ToString("0.#", ic) + "s-at-1x"
                    : "none",
                RewatchJumpFollow.FormatRide(rideChain, rideJoins), rideFrom ?? "(none)",
                RewatchJumpFollow.FormatJoins(lines)));
        }

        /// <summary>One Update of the follow (from <see cref="TickJump"/>, after the drive).</summary>
        private static void TickJumpFollow()
        {
            if (!followActive)
                return;
            if (state != RewatchState.Watching || restoreQueued || pendingLeave)
            {
                DropJumpFollow("state-" + state);
                return;
            }
            if (nextShipPhase != RewatchNextShipPhase.None)
            {
                DropJumpFollow("next-ship");
                return;
            }
            double now = NowUT();
            float real = RealNow();
            string watched = ReadWatchedRecordingId();
            if (followAwaitRecordingId != null)
            {
                if (string.Equals(watched, followAwaitRecordingId, StringComparison.Ordinal))
                {
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Jump follow rekeyed to={0} line={1} now={2} realS={3}", watched, WatchedFollowLine(watched) ?? "(none)",
                        RewatchDecisions.FormatUT(now), Math.Max(0.0, real - followAwaitStartReal).ToString("0.00", ic)));
                    followAwaitRecordingId = null;
                }
                else if (real - followAwaitStartReal >= RewatchJumpFollow.RekeyTimeoutRealSeconds)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Jump follow rekey timed out target={0} watched={1} now={2}: the far watch did not follow the hand-over",
                        followAwaitRecordingId, watched ?? "(none)", RewatchDecisions.FormatUT(now)));
                    NoteFollowFailure(followAwaitRecordingId);
                    followAwaitRecordingId = null;
                }
            }
            RewatchFollowPick pick = RewatchJumpFollow.Resolve(followLines, followLineId, now, followRideFromLineId, followRowUT);
            string watchedLine = WatchedFollowLine(watched);
            NoteFollowExempt(pick, watched);
            TickFollowSettle(pick, watched, watchedLine, now, real);
            int fails = string.Equals(followFailRecordingId, pick.RecordingId, StringComparison.Ordinal) ? followFails : 0;
            double sinceAttempt = float.IsNaN(followLastAttemptReal) ? double.NaN : real - followLastAttemptReal;
            bool running = jumpRunning || jumpPending;
            double arrivedUT = !running && lastJumpOutcome == RewatchJumpOutcome.Arrived ? lastJumpArrivedUT : double.NaN;
            if (!RewatchJumpFollow.WatchedPieceEnded(followLines, pick, watched, watchedLine, now))
                followEndedPieceSinceReal = float.NaN;
            else if (float.IsNaN(followEndedPieceSinceReal))
            {
                followEndedPieceSinceReal = real;
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Jump follow: the watch is on an ended recording of its line watched={0} pick={1} line={2} now={3}",
                    watched, pick.RecordingId, pick.LineId, RewatchDecisions.FormatUT(now)));
            }
            double endedPieceRealS = float.IsNaN(followEndedPieceSinceReal) ? double.NaN : real - followEndedPieceSinceReal;
            RewatchFollowStep step = RewatchJumpFollow.DecideTick(pick, watchedLine, running, now, arrivedUT,
                followAwaitRecordingId != null, sinceAttempt, fails, endedPieceRealS);
            switch (step)
            {
                case RewatchFollowStep.Done:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Jump follow done row={0} line={1} watched={2} now={3} transfers={4}",
                        followRowKey ?? "(ut)", followLineId, watched ?? "(none)", RewatchDecisions.FormatUT(now),
                        followTransfers));
                    // A held end belonged to a line the watch has left: the row's line has its own end.
                    ResetJumpFollowFields();
                    return;
                case RewatchFollowStep.GiveUp:
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Jump follow gave up row={0} line={1} pick={2} pickLine={3} why={4} watched={5} watchedLine={6} now={7} targetStartUT={8} fails={9}: the watch stays where it is",
                        followRowKey ?? "(ut)", followLineId, pick.RecordingId ?? "(none)", pick.LineId ?? "(none)",
                        pick.Why ?? "(none)", watched ?? "(none)", watchedLine ?? "(none)", RewatchDecisions.FormatUT(now),
                        FormatUTOrNone(pick.TargetStartUT), fails));
                    StopFollowAndReleaseHeldEnd();
                    return;
                case RewatchFollowStep.Transfer:
                    DoJumpFollowTransfer(pick, watched, watchedLine, now, real);
                    return;
                default:
                    return;
            }
        }

        private static void DoJumpFollowTransfer(RewatchFollowPick pick, string watched, string watchedLine,
            double now, float real)
        {
            followLastAttemptReal = real;
            bool took = JumpFollowTransferForTesting != null
                ? JumpFollowTransferForTesting(pick.RecordingId)
                : TransferToRecordingCore(pick.RecordingId, JumpFollowVia);
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            if (!took)
            {
                NoteFollowFailure(pick.RecordingId);
                bool running = jumpRunning || jumpPending;
                string retry = running ? "the next update" : "in " + RewatchJumpFollow.RetryRealSeconds.ToString("0.0", ic) + " s";
                // While the jump runs the follow retries every Update: the first refusal of a
                // recording is logged, the rest only as a rate-limited Verbose line.
                if (followFails <= 1 || !running)
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Jump follow switch refused to={0} line={1} from={2} fromLine={3} now={4} rate={5} fails={6}: tried again {7}",
                        pick.RecordingId, pick.LineId ?? "(none)", watched ?? "(none)", watchedLine ?? "(none)",
                        RewatchDecisions.FormatUT(now), rate.ToString("0.##", ic), followFails, retry));
                else
                    ParsekLog.VerboseRateLimited(Tag, "jump-follow-still-refused-" + pick.RecordingId,
                        string.Format(ic, "Jump follow switch still refused to={0} now={1} rate={2} fails={3}",
                            pick.RecordingId, RewatchDecisions.FormatUT(now), rate.ToString("0.##", ic), followFails));
                return;
            }
            followTransfers++;
            followTransfersVisit++;
            followAwaitRecordingId = pick.RecordingId;
            followAwaitStartReal = real;
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump follow switch to={0} line={1} from={2} fromLine={3} why={4} path={5}/{6} now={7} rate={8} jump={9} row={10}",
                pick.RecordingId, pick.LineId ?? "(none)", watched ?? "(none)", watchedLine ?? "(none)", pick.Why ?? "(none)",
                pick.PathIndex + 1, pick.PathLength, RewatchDecisions.FormatUT(now), rate.ToString("0.##", ic),
                jumpRunning ? "running" : "arrived", followRowKey ?? "(ut)"));
        }

        // The settle's clock: real time on the pick's line, counted while not paused.
        private static void TickFollowSettle(RewatchFollowPick pick, string watched, string watchedLine,
            double now, float real)
        {
            if (!followSettlePending)
                return;
            bool onLine = pick.Known && string.Equals(watchedLine, pick.LineId, StringComparison.Ordinal);
            if (!onLine || followAwaitRecordingId != null)
            {
                followSettleLastReal = float.NaN;
                return;
            }
            if (double.IsNaN(followSettleAccum))
            {
                followSettleAccum = 0.0;
                followSettleLastReal = real;
                ParsekLog.Info(Tag, string.Format(ic,
                    "Jump follow settle start watched={0} line={1} now={2}: the warp starts after {3} s at 1x",
                    watched ?? "(none)", watchedLine ?? "(none)", RewatchDecisions.FormatUT(now),
                    RewatchJumpFollow.StartSettleRealSeconds.ToString("0.#", ic)));
                return;
            }
            if (!float.IsNaN(followSettleLastReal) && !ReadPaused())
                followSettleAccum += Math.Max(0.0, real - followSettleLastReal);
            followSettleLastReal = real;
        }

        /// <summary>
        /// Whether the jump's drive waits this Update (from <see cref="TickJump"/>): a jump started
        /// on another branch holds the warp at 1x until the watch is on the pick's line and the
        /// settle ran (<see cref="RewatchJumpFollow.StartSettleRealSeconds"/> unpaused, at most
        /// <see cref="RewatchJumpFollow.SettleDeadlineRealSeconds"/> from the press); a warp key
        /// or a stock warp control meanwhile stops the jump the way it does during the warp, a
        /// rate raised by anything else goes back to 1x; a follow that stops releases it.
        /// </summary>
        private static bool JumpFollowHoldsDrive()
        {
            if (!followActive || !followSettlePending)
            {
                followSettlePending = false;
                return false;
            }
            if (ReadWarpKeyPressed())
            {
                EndJumpCancelled(RewatchJumpDrive.CancelWarpKey);
                return true;
            }
            string control = ConsumePlayerWarpControl();
            if (control != null)
            {
                ParsekLog.Info(Tag, "Jump: stopped by the player's stock warp control source=" + control + " (during the settle)");
                EndJumpCancelled(RewatchJumpDrive.CancelWarpControl);
                return true;
            }
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            if (rateIndex > 0)
            {
                // Not the player's (a key or a stock warp control stops the jump above): the
                // settle runs at 1x, so the rate goes back.
                ParsekLog.InfoRateLimited(Tag, "jump-follow-settle-rate-moved", string.Format(ic,
                    "Jump follow settle: the rate moved without the player rateIndex={0} rate={1}; back to 1x",
                    rateIndex, rate.ToString("0.##", ic)), 5.0);
                SetWarpRate(0, true);
                return true;
            }
            double sincePress = RealNow() - followBeginReal;
            if (RewatchJumpFollow.SettleHolds(followSettleAccum, sincePress))
            {
                ParsekLog.VerboseRateLimited(Tag, "jump-follow-settle",
                    "Jump follow settle: the warp waits for the switch and the settle at 1x", 1.0);
                return true;
            }
            followSettlePending = false;
            bool deadline = double.IsNaN(followSettleAccum)
                || followSettleAccum < RewatchJumpFollow.StartSettleRealSeconds;
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump follow settled watched={0} now={1} settledS={2} sincePressS={3}{4}: the warp starts",
                ReadWatchedRecordingId() ?? "(none)", RewatchDecisions.FormatUT(NowUT()),
                double.IsNaN(followSettleAccum) ? "none" : followSettleAccum.ToString("0.00", ic),
                sincePress.ToString("0.00", ic), deadline ? " (deadline)" : ""));
            return false;
        }

        private static void NoteFollowExempt(RewatchFollowPick pick, string watched)
        {
            followExemptPick = pick.Known && !string.Equals(pick.RecordingId, watched, StringComparison.Ordinal)
                ? pick.RecordingId : null;
            followExemptUpcoming = pick.Known ? pick.UpcomingRecordingId : null;
        }

        /// <summary>
        /// The playback policy's question for the warp mesh hide: the follow needs
        /// <paramref name="recordingId"/>'s ghost built at any warp (the ghost it hands the watch
        /// to now, or the side of the next separation on the path), as the watch's own successor
        /// is (todo WATCH-CHAIN-SEAM-WARP-HIDDEN).
        /// </summary>
        internal static bool IsJumpFollowWarpExempt(string recordingId)
        {
            if (!followActive || string.IsNullOrEmpty(recordingId))
                return false;
            return string.Equals(recordingId, followExemptPick, StringComparison.Ordinal)
                || string.Equals(recordingId, followExemptUpcoming, StringComparison.Ordinal);
        }

        /// <summary>
        /// The mission's end while the follow moves the camera (from <see cref="RequestEnd"/>): the
        /// watched vessel ended before the watch reached the row's line, so the follow, not the
        /// end, takes the camera. The same on the row's line while the watched recording has ended
        /// and another one of the line flies. Held (true) once logged; raised again if the follow
        /// stops short.
        /// </summary>
        private static bool HoldEndForJumpFollow()
        {
            if (!followActive)
                return false;
            string watchedNow = ReadWatchedRecordingId();
            string line = WatchedFollowLine(watchedNow);
            if (string.Equals(line, followLineId, StringComparison.Ordinal))
            {
                double now = NowUT();
                RewatchFollowPick pick = RewatchJumpFollow.Resolve(followLines, followLineId, now, followRideFromLineId, followRowUT);
                if (!RewatchJumpFollow.WatchedPieceEnded(followLines, pick, watchedNow, line, now))
                    return false;
            }
            if (!followHeldEnd)
                ParsekLog.Info(Tag, string.Format(ic,
                    "End request reason=MissionEnded held: the jump's follow moves the watch to line={0} (row={1} watched={2})",
                    followLineId ?? "(none)", followRowKey ?? "(ut)", ReadWatchedRecordingId() ?? "(none)"));
            followHeldEnd = true;
            return true;
        }

        /// <summary>
        /// The end approach while the follow moves the camera (from the approach's Update): the
        /// watched line's end is not the visit's until the watch is on the row's line.
        /// </summary>
        private static bool JumpFollowOwnsEndApproach()
        {
            if (!followActive || string.Equals(WatchedFollowLine(ReadWatchedRecordingId()), followLineId,
                    StringComparison.Ordinal))
                return false;
            ParsekLog.VerboseRateLimited(Tag, "end-approach-jump-follow",
                "End approach: held while the jump's follow moves the watch to line=" + (followLineId ?? "(none)"), 2.0);
            return true;
        }

        // The follow stopped before the row's line: a held mission end is raised again.
        private static void StopFollowAndReleaseHeldEnd()
        {
            bool held = followHeldEnd;
            ResetJumpFollowFields();
            if (!held)
                return;
            ParsekLog.Info(Tag, "End request reason=MissionEnded released: the jump's follow stopped short");
            RequestEnd(RewatchLeaveReason.MissionEnded);
        }

        /// <summary>Cancel reason of a Profile jump stopped by <c>[</c> or <c>]</c> (time back to 1x).</summary>
        internal const string CycleKeyCancelReason = "cycle-key";

        /// <summary>
        /// The cycle key's first press during a warp (<see cref="RewatchJumpFollow.CycleKeyDropsToRealTime"/>):
        /// a running or queued Profile jump is stopped (its cancel sets 1x), any other warp is set
        /// to 1x at once. True when the press was used that way: the caller does not step.
        /// </summary>
        internal static bool TryDropToRealTimeForCycleKey(string key)
        {
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            bool jump = jumpRunning || jumpPending;
            bool watching = state == RewatchState.Watching && !restoreQueued && !pendingLeave;
            if (!RewatchJumpFollow.CycleKeyDropsToRealTime(watching, rate, jump))
                return false;
            if (jump)
                RequestCancelJump(CycleKeyCancelReason);
            // A running jump's cancel sets 1x itself; a queued one never warped, the player's warp did.
            if (!jumpRunning && rateIndex > 0)
                SetWarpRate(0, true);
            ParsekLog.Info(Tag, string.Format(ic,
                "Cycle key {0} during warp rate={1} rateIndex={2} jump={3}: time to 1x{4}; the next press steps the watch",
                key ?? "(none)", rate.ToString("0.##", ic), rateIndex, jumpRunning ? "running" : jumpPending ? "queued" : "none",
                jump ? " (the Profile jump is stopped)" : ""));
            return true;
        }

        private static void NoteFollowFailure(string recordingId)
        {
            if (!string.Equals(followFailRecordingId, recordingId, StringComparison.Ordinal))
            {
                followFailRecordingId = recordingId;
                followFails = 0;
            }
            followFails++;
        }

        /// <summary>The follow stops (logged once when one was running).</summary>
        private static void DropJumpFollow(string why)
        {
            DropJumpFollow(why, true);
        }

        /// <summary>
        /// <see cref="DropJumpFollow(string)"/>; <paramref name="releaseHeldEnd"/> false forgets a
        /// held mission end instead of raising it (a player's step: the camera left that ship).
        /// </summary>
        private static void DropJumpFollow(string why, bool releaseHeldEnd)
        {
            if (!releaseHeldEnd)
                followHeldEnd = false;
            if (!followActive)
                return;
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump follow dropped why={0} row={1} line={2} watched={3} transfers={4}",
                why ?? "(none)", followRowKey ?? "(ut)", followLineId ?? "(none)", ReadWatchedRecordingId() ?? "(none)",
                followTransfers));
            StopFollowAndReleaseHeldEnd();
        }

        private static string WatchedFollowLine(string watched)
        {
            RewatchMemberLine line = RewatchJumpRows.FindMemberLine(followLines, watched);
            return line != null ? line.LineId : null;
        }

        private static string FormatPath(List<RewatchMemberLine> path)
        {
            if (path == null || path.Count == 0)
                return "(none)";
            var parts = new string[path.Count];
            for (int i = 0; i < path.Count; i++)
                parts[i] = path[i].LineId + "@" + FormatUTOrNone(RewatchJumpFollow.LineStartUT(path[i]));
            return string.Join(">", parts);
        }

        private static void ResetJumpFollowFields()
        {
            followActive = false;
            followLineId = null;
            followRowKey = null;
            followRideFromLineId = null;
            followRowUT = double.NaN;
            followLines = null;
            followAwaitRecordingId = null;
            followAwaitStartReal = 0f;
            followLastAttemptReal = float.NaN;
            followFailRecordingId = null;
            followFails = 0;
            followTransfers = 0;
            followSettlePending = false;
            followSettleAccum = double.NaN;
            followSettleLastReal = float.NaN;
            followBeginReal = 0f;
            followExemptPick = null;
            followExemptUpcoming = null;
            followHeldEnd = false;
            followEndedPieceSinceReal = float.NaN;
        }

        /// <summary>The follow's state leaves with the visit.</summary>
        private static void ClearJumpFollow()
        {
            // The visit is leaving: nothing is raised again.
            followHeldEnd = false;
            DropJumpFollow("visit-cleared");
            ResetJumpFollowFields();
            followTransfersVisit = 0;
        }

        private static void ResetJumpFollowTestSeams()
        {
            JumpFollowTransferForTesting = null;
        }
    }
}
