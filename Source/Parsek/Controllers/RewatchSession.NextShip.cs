using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>Where the next-ship hand-over stands (docs/dev/design-mission-rewatch.md 14).</summary>
    internal enum RewatchNextShipPhase
    {
        None,
        /// <summary>A ship that could take the camera has no ghost yet: 1x, the warp raise blocked, until the ghosts are built.</summary>
        WaitGhosts,
        /// <summary>"Next: &lt;ship&gt; in N" counts down at 1x; the warp raise is blocked.</summary>
        Counting,
        /// <summary>The camera was handed over (the jump, or a player's step that dropped a countdown); waiting for the far watch to follow it.</summary>
        AwaitRekey,
    }

    /// <summary>
    /// The end of the whole mission (docs/dev/design-mission-rewatch.md 14; owner interview
    /// 2026-12-10): when the watched ship's line ends and another mission ship still flies, the
    /// visit stays in Watching, counts "Next: &lt;ship&gt; in N" down at 1x, then moves the camera
    /// to that ship; only when no ship is left does the end countdown take the visit back. The
    /// decisions are pure in <see cref="RewatchDecisions"/> (<c>RewatchDecisions.NextShip.cs</c>).
    /// </summary>
    internal static partial class RewatchSession
    {
        private const string NextShipSourceApproach = "approach";
        private const string NextShipSourceFarWatchEnd = "far-watch-end";
        private const string NextShipRekeyJump = "jump";
        private const string NextShipRekeyPlayerStep = "player-step";

        private static RewatchNextShipPhase nextShipPhase = RewatchNextShipPhase.None;
        private static RewatchNextShipCandidate nextShipTarget;
        private static string nextShipSource;
        private static string nextShipFromRecordingId;
        private static string nextShipFromLineId;
        private static double nextShipFromEndUT = double.NaN;
        // The old line's end the pick measures from (its end, or its explosion's UT), NaN when unknown.
        private static double nextShipFromPickEndUT = double.NaN;
        private static double nextShipCounted;
        private static float nextShipLastReal;
        private static bool nextShipCountingAt1x;
        private static int nextShipShown;
        private static int nextShipWarpDrops;
        // The next ship stands beside the old one: the count shows no text (IsQuietNextShip).
        private static bool nextShipQuiet;
        // The count runs past the old line's end (design 14.1 rule 3): no deadline any more.
        private static bool nextShipPastEnd;
        private static float nextShipWaitStartReal;
        // The real time the clock has been at 1x since (NaN: warping, paused or not read yet).
        private static float nextShipAt1xSinceReal = float.NaN;
        private static float nextShipRekeyStartReal;
        private static string nextShipRekeyReason;
        // The line end the approach decided has no next ship (watched recording, line, end UT):
        // its own countdown then runs at the line's end as before.
        private static string nextShipEndDecidedKey;
        // The explosion wait was logged for this line end.
        private static string nextShipWaitLoggedKey;
        private static int nextShipJumps;
        private static int nextShipCountdowns;

        /// <summary>Test seam: the mission's ghost rows before the line join (null = the far watch's live rows).</summary>
        internal static Func<List<RewatchNextShipCandidate>> NextShipRowsForTesting;
        /// <summary>Test seam: the camera hand-over to a recording id; true when it took (null = the watch controller's).</summary>
        internal static Func<string, bool> NextShipTransferForTesting;
        /// <summary>Test seam: the watched ship's body (null = the drone's).</summary>
        internal static Func<string> WatchedBodyForTesting;

        internal static RewatchNextShipPhase NextShipPhase => nextShipPhase;
        internal static string NextShipTargetId => nextShipPhase == RewatchNextShipPhase.None ? null : nextShipTarget.RecordingId;
        /// <summary>Jumps to a next ship this visit.</summary>
        internal static int NextShipJumps => nextShipJumps;
        /// <summary>Next-ship countdowns started this visit.</summary>
        internal static int NextShipCountdowns => nextShipCountdowns;

        /// <summary>
        /// One Watching Update of the hand-over: true while a countdown or its hand-over owns the
        /// Update (the end approach then waits).
        /// </summary>
        private static bool TickNextShip()
        {
            NoteNextShipWarp();
            switch (nextShipPhase)
            {
                case RewatchNextShipPhase.WaitGhosts:
                    return TickNextShipWait();
                case RewatchNextShipPhase.Counting:
                    TickNextShipCountdown();
                    return true;
                case RewatchNextShipPhase.AwaitRekey:
                    return TickNextShipRekey();
                default:
                    return false;
            }
        }

        /// <summary>How long the clock has run at 1x, for the ghosts the warp hide held back.</summary>
        private static void NoteNextShipWarp()
        {
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            if (ReadPaused() || !RewatchDecisions.IsWarpAt1x(rateIndex, rate))
                nextShipAt1xSinceReal = float.NaN;
            else if (float.IsNaN(nextShipAt1xSinceReal))
                nextShipAt1xSinceReal = RealNow();
        }

        private static double NextShipSecondsAt1x()
        {
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            return float.IsNaN(nextShipAt1xSinceReal) || !RewatchDecisions.IsWarpAt1x(rateIndex, rate)
                ? 0.0 : Math.Max(0.0, RealNow() - nextShipAt1xSinceReal);
        }

        /// <summary>
        /// The wait before the pick (design 14.1 rule 2): time warp to 1x (the raise is blocked),
        /// then the decision again each Update until every ship that could take the camera has a
        /// placed ghost, or the ghosts had their <see cref="RewatchDecisions.NextShipGhostSettleRealSeconds"/>
        /// at 1x. True while the wait, or the countdown that follows it, owns the Update.
        /// </summary>
        private static bool TickNextShipWait()
        {
            if (ReadPaused())
                return true;
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            if (!RewatchDecisions.IsWarpAt1x(rateIndex, rate))
            {
                nextShipWarpDrops++;
                ParsekLog.InfoRateLimited(Tag, "next-ship-wait-warp", string.Format(ic,
                    "NextShip wait: time warp to 1x from rateIndex={0} rate={1} (drop {2})",
                    rateIndex, rate.ToString("0.##", ic), nextShipWarpDrops), 1.0);
                DropWarpTo1x();
                return true;
            }
            string from = nextShipFromRecordingId;
            string source = nextShipSource;
            RewatchLineEnd end = ReadWatchedLineEnd(from);
            bool farWatchEnded = string.Equals(source, NextShipSourceFarWatchEnd, StringComparison.Ordinal);
            RewatchLineEndDecision d = DecideNextShipNow(end, farWatchEnded, from);
            if (d.Step == RewatchLineEndStep.WaitForGhosts)
                return true;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip wait over source={0} from={1} now={2} realS={3} at1xS={4} ghostsPending={5} warpDrops={6}",
                source, from ?? "(none)", RewatchDecisions.FormatUT(NowUT()),
                Math.Max(0.0, RealNow() - nextShipWaitStartReal).ToString("0.00", ic),
                NextShipSecondsAt1x().ToString("0.00", ic), d.Pick.GhostsPending, nextShipWarpDrops));
            ResetNextShipFields();
            if (ApplyNextShipDecision(d, end, from, source))
                return true;
            // No ship: the end runs from the state that asked, as without the wait. A far watch
            // that ended during it asked for the end once and was ignored (RequestEnd).
            if (farWatchEnded || string.IsNullOrEmpty(ReadWatchedRecordingId()))
            {
                BeginEnding(RewatchLeaveReason.MissionEnded);
                return true;
            }
            MarkNextShipEndDecided(end);
            ApplyEndingWarpLock(RewatchDecisions.EndingBlocksWarpRaise(state), "next-ship-wait-over");
            return false;
        }

        /// <summary>
        /// The old ship's own real spawn waits while the camera is being handed over (design 14.1
        /// rule 3): a count that runs past its end must not let it turn real under the camera.
        /// </summary>
        internal static bool HoldsRealSpawnOf(string recordingId)
        {
            return state == RewatchState.Watching && nextShipPhase != RewatchNextShipPhase.None
                && !string.IsNullOrEmpty(recordingId)
                && string.Equals(recordingId, nextShipFromRecordingId, StringComparison.Ordinal);
        }

        private static bool TickNextShipRekey()
        {
            string watched = ReadWatchedRecordingId();
            float real = RealNow();
            double waited = Math.Max(0.0, real - nextShipRekeyStartReal);
            if (!string.IsNullOrEmpty(watched) && !string.Equals(watched, nextShipFromRecordingId, StringComparison.Ordinal))
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "NextShip rekeyed from={0} to={1} via={2} realS={3}",
                    nextShipFromRecordingId ?? "(none)", watched, nextShipRekeyReason ?? "(none)", waited.ToString("0.00", ic)));
                ResetNextShipFields();
                return false;
            }
            if (waited < RewatchDecisions.NextShipRekeyTimeoutRealSeconds)
                return true;
            if (string.Equals(nextShipRekeyReason, NextShipRekeyJump, StringComparison.Ordinal))
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "NextShip jump did not take target={0} from={1} watched={2} realS={3}: the end countdown runs",
                    nextShipTarget.RecordingId ?? "(none)", nextShipFromRecordingId ?? "(none)", watched ?? "(none)",
                    waited.ToString("0.00", ic)));
                ResetNextShipFields();
                BeginEnding(RewatchLeaveReason.MissionEnded);
                return true;
            }
            ParsekLog.Verbose(Tag, string.Format(ic,
                "NextShip rekey wait over via={0} from={1} watched={2} realS={3}: the approach resumes",
                nextShipRekeyReason ?? "(none)", nextShipFromRecordingId ?? "(none)", watched ?? "(none)",
                waited.ToString("0.00", ic)));
            ResetNextShipFields();
            return false;
        }

        /// <summary>
        /// The countdown: time warp to 1x first (the raise is blocked; a warp set anyway is
        /// dropped and the count waits), one number a second of real time at 1x, then the jump.
        /// </summary>
        private static void TickNextShipCountdown()
        {
            if (TickNextShipDeadline())
                return;
            float now = RealNow();
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            bool paused = ReadPaused();
            bool at1x = !paused && RewatchDecisions.IsWarpAt1x(rateIndex, rate);
            if (at1x && nextShipCountingAt1x)
                nextShipCounted += Math.Max(0.0, now - nextShipLastReal);
            nextShipLastReal = now;
            nextShipCountingAt1x = at1x;
            int number;
            RewatchEndingStep step = RewatchDecisions.DecideEndingTick(paused, rateIndex, rate, nextShipCounted,
                nextShipShown, out number);
            switch (step)
            {
                case RewatchEndingStep.Paused:
                    ParsekLog.VerboseRateLimited(Tag, "next-ship-paused",
                        "NextShip countdown: the game is paused; the countdown waits", 2.0);
                    break;
                case RewatchEndingStep.DropWarp:
                    nextShipWarpDrops++;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip countdown: time warp to 1x from rateIndex={0} rate={1} (drop {2}; the countdown waits for 1x, {3} s counted)",
                        rateIndex, rate.ToString("0.##", ic), nextShipWarpDrops, nextShipCounted.ToString("0.0", ic)));
                    DropWarpTo1x();
                    break;
                case RewatchEndingStep.WaitWarp:
                    ParsekLog.VerboseRateLimited(Tag, "next-ship-warp-wait",
                        "NextShip countdown: waiting for the rate to reach 1x rate=" + rate.ToString("0.##", ic), 1.0);
                    break;
                case RewatchEndingStep.Show:
                    nextShipShown = number;
                    if (!nextShipQuiet)
                        ShowVisitMessage(RewatchDecisions.NextShipCountdownText(nextShipTarget.Name, number), 2f);
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip countdown {0} target={1} name=\"{2}\" ({3} s counted at 1x)",
                        number, nextShipTarget.RecordingId ?? "(none)", nextShipTarget.Name ?? "",
                        nextShipCounted.ToString("0.0", ic)));
                    break;
                case RewatchEndingStep.Leave:
                    DoNextShipJump();
                    break;
            }
        }

        /// <summary>
        /// The old ship is still watched in an approach's countdown (design 14.1 rule 3): when the
        /// clock reaches <see cref="RewatchDecisions.NextShipCutShortLeadSeconds"/> before its end
        /// (a warp the count dropped, a late decision) the jump happens at once; inside
        /// <see cref="RewatchDecisions.NextShipMinJumpLeadSeconds"/> no jump can land in time, so
        /// the count runs on past the end while <see cref="HoldsRealSpawnOf"/> keeps the old ship
        /// from turning real under the camera. True when the countdown's Update was taken.
        /// </summary>
        private static bool TickNextShipDeadline()
        {
            if (nextShipPastEnd || !string.Equals(nextShipSource, NextShipSourceApproach, StringComparison.Ordinal)
                || !RewatchEndApproach.HasEnd(nextShipFromEndUT))
                return false;
            double now = NowUT();
            double secondsToOldEnd = nextShipFromEndUT - now;
            switch (RewatchDecisions.DecideNextShipDeadline(secondsToOldEnd))
            {
                case RewatchNextShipDeadline.JumpNow:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip countdown cut short target={0} from={1} secondsToOldEnd={2} shown={3} ({4} s counted): the jump happens now, before the old line's end",
                        nextShipTarget.RecordingId ?? "(none)", nextShipFromRecordingId ?? "(none)",
                        secondsToOldEnd.ToString("0.00", ic), nextShipShown, nextShipCounted.ToString("0.0", ic)));
                    DoNextShipJump();
                    return true;
                case RewatchNextShipDeadline.PastEnd:
                    nextShipPastEnd = true;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip countdown runs past the old end target={0} from={1} secondsToOldEnd={2} minLeadS={3}: no jump lands before it; the old ship's real spawn waits for the jump",
                        nextShipTarget.RecordingId ?? "(none)", nextShipFromRecordingId ?? "(none)",
                        secondsToOldEnd.ToString("0.00", ic),
                        RewatchDecisions.NextShipMinJumpLeadSeconds.ToString("0.0", ic)));
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The next-ship decision at the watched line's end (design 14): from the approach (the
        /// decision point before the end) or the far watch's end. True when a countdown, or the
        /// wait for the ghosts before it, started.
        /// </summary>
        private static bool DecideNextShipAtLineEnd(RewatchLineEnd end, bool farWatchEnded, string source)
        {
            string from = ReadWatchedRecordingId();
            return ApplyNextShipDecision(DecideNextShipNow(end, farWatchEnded, from), end, from, source);
        }

        private static RewatchLineEndDecision DecideNextShipNow(RewatchLineEnd end, bool farWatchEnded, string from)
        {
            return RewatchDecisions.DecideLineEnd(end.EndsInExplosion, farWatchEnded, jumpRunning || jumpPending,
                CollectNextShipRows(end.LineId, from), ReadNextShipWatchedBody(), RewatchDecisions.EndCountdownSeconds,
                NowUT(), NextShipPickEndUT(end), NextShipSecondsAt1x());
        }

        // The old line's end the pick measures from: its end, or its explosion's UT.
        private static double NextShipPickEndUT(RewatchLineEnd end)
        {
            return RewatchEndApproach.HasEnd(end.EndUT) ? end.EndUT
                : (end.EndsInExplosion ? end.ExplosionUT : double.NaN);
        }

        private static bool ApplyNextShipDecision(RewatchLineEndDecision d, RewatchLineEnd end, string from, string source)
        {
            double now = NowUT();
            string body = ReadNextShipWatchedBody();
            double lineEnd = NextShipPickEndUT(end);
            switch (d.Step)
            {
                case RewatchLineEndStep.WaitForGhosts:
                    nextShipPhase = RewatchNextShipPhase.WaitGhosts;
                    nextShipSource = source;
                    nextShipFromRecordingId = from;
                    nextShipFromLineId = end.LineId;
                    nextShipWaitStartReal = RealNow();
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip wait source={0} step=WaitForGhosts why={1} from={2} line={3} lineEndUT={4} now={5} candidates={6} {7} ghostsPending={8} at1xS={9}: 1x until the ghosts are built, then the pick",
                        source, d.Why ?? "(none)", from ?? "(none)", end.LineId ?? "(none)", FormatUTOrNone(lineEnd),
                        RewatchDecisions.FormatUT(now), d.Pick.Candidates, RewatchDecisions.FormatNextShipSkips(d.Pick),
                        d.Pick.GhostsPending, NextShipSecondsAt1x().ToString("0.00", ic)));
                    ApplyEndingWarpLock(true, "next-ship-wait");
                    DropWarpTo1x();
                    return true;
                case RewatchLineEndStep.WaitForExplosion:
                    NoteNextShipWaitForExplosion(end, now);
                    return false;
                case RewatchLineEndStep.EndRewatch:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip none source={0} step=EndRewatch why={1} from={2} line={3} lineEndUT={4} now={5} candidates={6} {7} body={8}: the end countdown runs",
                        source, d.Why ?? "(none)", from ?? "(none)", end.LineId ?? "(none)", FormatUTOrNone(lineEnd),
                        RewatchDecisions.FormatUT(now), d.Pick.Candidates, RewatchDecisions.FormatNextShipSkips(d.Pick),
                        body ?? "(none)"));
                    return false;
                default:
                    RewatchNextShipCandidate t = d.Pick.Target;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip pick source={0} step=CountdownThenJump why={1} from={2} line={3} lineEndUT={4} now={5} candidates={6} {7} target={8} name=\"{9}\" body={10} distM={11} targetEndUT={12} sameBody={13}",
                        source, d.Why ?? "(none)", from ?? "(none)", end.LineId ?? "(none)", FormatUTOrNone(lineEnd),
                        RewatchDecisions.FormatUT(now), d.Pick.Candidates, RewatchDecisions.FormatNextShipSkips(d.Pick),
                        t.RecordingId ?? "(none)", t.Name ?? "", t.Body ?? "(none)",
                        double.IsNaN(t.Distance) ? "?" : t.Distance.ToString("0", ic), FormatUTOrNone(t.LineEndUT),
                        d.Pick.SameBody ? "true" : "false"));
                    BeginNextShipCountdown(t, d.Pick.SameBody, end, from, source, now, lineEnd);
                    return true;
            }
        }

        /// <summary>The far watch's end in Watching (design 14): a ship still flying takes the camera after a countdown.</summary>
        private static bool TryNextShipOnFarWatchEnd()
        {
            RewatchLineEnd end = ReadWatchedLineEnd(ReadWatchedRecordingId());
            return DecideNextShipAtLineEnd(end, true, NextShipSourceFarWatchEnd);
        }

        private static void BeginNextShipCountdown(RewatchNextShipCandidate target, bool sameBody, RewatchLineEnd end,
            string from, string source, double now, double pickEndUT)
        {
            nextShipPhase = RewatchNextShipPhase.Counting;
            nextShipTarget = target;
            nextShipSource = source;
            nextShipFromRecordingId = from;
            nextShipFromLineId = end.LineId;
            nextShipFromEndUT = end.EndUT;
            nextShipFromPickEndUT = pickEndUT;
            double secondsToOldEnd = string.Equals(source, NextShipSourceApproach, StringComparison.Ordinal)
                && RewatchEndApproach.HasEnd(end.EndUT) ? end.EndUT - now : double.NaN;
            nextShipCounted = RewatchDecisions.NextShipInitialCountedSeconds(secondsToOldEnd);
            nextShipLastReal = 0f;
            nextShipCountingAt1x = false;
            nextShipShown = 0;
            nextShipWarpDrops = 0;
            nextShipPastEnd = false;
            nextShipQuiet = RewatchDecisions.IsQuietNextShip(
                string.Equals(source, NextShipSourceApproach, StringComparison.Ordinal), sameBody, target.Distance);
            nextShipRekeyReason = null;
            nextShipCountdowns++;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip countdown start target={0} from={1} source={2} initialCountedS={3} secondsToOldEnd={4} text={5}",
                target.RecordingId ?? "(none)", from ?? "(none)", source,
                nextShipCounted.ToString("0.0", ic),
                double.IsNaN(secondsToOldEnd) ? "none" : secondsToOldEnd.ToString("0.0", ic),
                nextShipQuiet ? "none-beside" : "shown"));
            ApplyEndingWarpLock(true, "next-ship-countdown");
        }

        /// <summary>
        /// The jump at the countdown's end: the target is checked again with the pick's own rule
        /// at the jump's clock (still flying, and on for <see cref="RewatchDecisions.NextShipMinFlySeconds"/>
        /// past the later of now and the old line's end); a target gone is replaced silently by a
        /// fresh pick; with none left the end countdown runs. The camera moves through the watch controller's step, as [ ]
        /// does; no second message.
        /// </summary>
        private static void DoNextShipJump()
        {
            double now = NowUT();
            string body = ReadNextShipWatchedBody();
            List<RewatchNextShipCandidate> rows = CollectNextShipRows(nextShipFromLineId, nextShipFromRecordingId);
            RewatchNextShipCandidate target = nextShipTarget;
            var still = new List<RewatchNextShipCandidate>();
            for (int i = 0; i < rows.Count; i++)
                if (string.Equals(rows[i].RecordingId, target.RecordingId, StringComparison.Ordinal))
                    still.Add(rows[i]);
            RewatchNextShipPick keep = RewatchDecisions.PickNextShip(still, body, 0.0, now, nextShipFromPickEndUT);
            if (keep.Found)
                target = keep.Target;
            else
            {
                RewatchNextShipPick repick = RewatchDecisions.PickNextShip(rows, body, 0.0, now, nextShipFromPickEndUT);
                if (!repick.Found)
                {
                    ParsekLog.Info(Tag, string.Format(ic,
                        "NextShip none source=jump step=EndRewatch why={0} from={1} target={2} now={3} candidates={4} {5}: the target is gone and no other ship flies; the end countdown runs",
                        repick.Why ?? "(none)", nextShipFromRecordingId ?? "(none)", target.RecordingId ?? "(none)",
                        RewatchDecisions.FormatUT(now), repick.Candidates, RewatchDecisions.FormatNextShipSkips(repick)));
                    ClearVisitMessage();
                    ResetNextShipFields();
                    BeginEnding(RewatchLeaveReason.MissionEnded);
                    return;
                }
                ParsekLog.Info(Tag, string.Format(ic,
                    "NextShip jump retarget from={0} to={1} name=\"{2}\" why={3}",
                    target.RecordingId ?? "(none)", repick.Target.RecordingId ?? "(none)", repick.Target.Name ?? "",
                    repick.Why ?? "(none)"));
                target = repick.Target;
            }
            bool took = NextShipTransferForTesting != null
                ? NextShipTransferForTesting(target.RecordingId)
                : TransferToRecordingCore(target.RecordingId);
            ClearVisitMessage();
            double lead = RewatchEndApproach.HasEnd(nextShipFromEndUT) ? nextShipFromEndUT - now : double.NaN;
            if (!took)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "NextShip jump did not take target={0} from={1} now={2}: the watch refused the hand-over; the end countdown runs",
                    target.RecordingId ?? "(none)", nextShipFromRecordingId ?? "(none)", RewatchDecisions.FormatUT(now)));
                ResetNextShipFields();
                BeginEnding(RewatchLeaveReason.MissionEnded);
                return;
            }
            nextShipJumps++;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip jump target={0} name=\"{1}\" body={2} from={3} now={4} oldLineEndUT={5} leadS={6} countedS={7} warpDrops={8} source={9}",
                target.RecordingId ?? "(none)", target.Name ?? "", target.Body ?? "(none)",
                nextShipFromRecordingId ?? "(none)", RewatchDecisions.FormatUT(now), FormatUTOrNone(nextShipFromEndUT),
                double.IsNaN(lead) ? "none" : lead.ToString("0.00", ic), nextShipCounted.ToString("0.0", ic),
                nextShipWarpDrops, nextShipSource ?? "(none)"));
            nextShipTarget = target;
            nextShipPhase = RewatchNextShipPhase.AwaitRekey;
            nextShipRekeyReason = NextShipRekeyJump;
            nextShipRekeyStartReal = RealNow();
            ApplyEndingWarpLock(RewatchDecisions.EndingBlocksWarpRaise(state), "next-ship-jump");
        }

        /// <summary>
        /// A player's [ or ] that moved the camera (S8): the player wins; a running countdown is
        /// dropped and the approach starts again on the ship the far watch follows next.
        /// </summary>
        internal static void NotePlayerMemberStep()
        {
            // The player's step wins over a Profile jump's follow too (13.9).
            DropJumpFollow("player-step", false);
            if (state != RewatchState.Watching || (nextShipPhase != RewatchNextShipPhase.Counting
                    && nextShipPhase != RewatchNextShipPhase.WaitGhosts))
                return;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip countdown dropped why={0} target={1} from={2} ({3} s counted)",
                NextShipRekeyPlayerStep, nextShipTarget.RecordingId ?? "(none)", nextShipFromRecordingId ?? "(none)",
                nextShipCounted.ToString("0.0", ic)));
            ClearVisitMessage();
            string from = ReadWatchedRecordingId() ?? nextShipFromRecordingId;
            ResetNextShipFields();
            nextShipPhase = RewatchNextShipPhase.AwaitRekey;
            nextShipFromRecordingId = from;
            nextShipRekeyReason = NextShipRekeyPlayerStep;
            nextShipRekeyStartReal = RealNow();
            ApplyEndingWarpLock(RewatchDecisions.EndingBlocksWarpRaise(state), "next-ship-" + NextShipRekeyPlayerStep);
        }

        /// <summary>A hand-over in progress is dropped (an end request that is not the mission's end, the Ending).</summary>
        private static void DropNextShip(string why, bool releaseLock)
        {
            if (nextShipPhase == RewatchNextShipPhase.None)
                return;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip countdown dropped why={0} target={1} phase={2}",
                why ?? "(none)", nextShipTarget.RecordingId ?? "(none)", nextShipPhase));
            if (nextShipPhase == RewatchNextShipPhase.Counting)
                ClearVisitMessage();
            ResetNextShipFields();
            if (releaseLock)
                ApplyEndingWarpLock(RewatchDecisions.EndingBlocksWarpRaise(state), "next-ship-" + (why ?? "dropped"));
        }

        private static string NextShipEndKey(RewatchLineEnd end)
        {
            return (endApproachRecordingId ?? "") + "|" + (end.LineId ?? "") + "|" + end.EndUT.ToString("R", ic);
        }

        private static bool IsNextShipEndDecided(RewatchLineEnd end)
        {
            return nextShipEndDecidedKey != null
                && string.Equals(nextShipEndDecidedKey, NextShipEndKey(end), StringComparison.Ordinal);
        }

        private static void MarkNextShipEndDecided(RewatchLineEnd end)
        {
            nextShipEndDecidedKey = NextShipEndKey(end);
        }

        /// <summary>One line per line end: the explosion plays first; the far watch's end after the wreck hold decides.</summary>
        private static void NoteNextShipWaitForExplosion(RewatchLineEnd end, double now)
        {
            string key = (endApproachRecordingId ?? "") + "|" + (end.LineId ?? "") + "|" + end.ExplosionUT.ToString("R", ic);
            if (string.Equals(key, nextShipWaitLoggedKey, StringComparison.Ordinal))
                return;
            nextShipWaitLoggedKey = key;
            ParsekLog.Info(Tag, string.Format(ic,
                "NextShip wait source=approach step=WaitForExplosion why={0} from={1} line={2} explosionUT={3} now={4}: the explosion plays, the far watch's end after the wreck hold decides",
                RewatchDecisions.NextShipWhyExplosionFirst, endApproachRecordingId ?? "(none)", end.LineId ?? "(none)",
                FormatUTOrNone(end.ExplosionUT), RewatchDecisions.FormatUT(now)));
        }

        /// <summary>
        /// The original-pass end of the line holding <paramref name="recordingId"/> (owner item 5),
        /// from the visit's cached Profile lines while they are current; NaN when unknown.
        /// </summary>
        internal static double MemberLineEndUT(string recordingId)
        {
            if (!endApproachCached || endApproachEnd.MemberLines == null
                || endApproachStateVersion != RecordingStore.StateVersion
                || !string.Equals(endApproachTreeId, missionTreeId, StringComparison.Ordinal))
                return double.NaN;
            RewatchMemberLine line = RewatchJumpRows.FindMemberLine(endApproachEnd.MemberLines, recordingId);
            return line != null ? line.EndUT : double.NaN;
        }

        private static List<RewatchNextShipCandidate> CollectNextShipRows(string watchedLineId, string watchedRecordingId)
        {
            List<RewatchNextShipCandidate> raw = NextShipRowsForTesting != null
                ? NextShipRowsForTesting()
                : CollectNextShipRowsCore(missionTreeId, ReadNextShipWatchedBody());
            return RewatchDecisions.JoinMemberLines(raw, endApproachEnd.MemberLines, watchedLineId, watchedRecordingId, NowUT());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<RewatchNextShipCandidate> CollectNextShipRowsCore(string treeId, string watchedBody)
        {
            try
            {
                ParsekFlight flight = ParsekFlight.Instance;
                if (flight == null || string.IsNullOrEmpty(treeId))
                    return new List<RewatchNextShipCandidate>();
                return flight.CollectRewatchShipRowsForSession(treeId, watchedBody)
                    ?? new List<RewatchNextShipCandidate>();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "NextShip rows threw " + ex.GetType().Name + ": " + ex.Message);
                return new List<RewatchNextShipCandidate>();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TransferToRecordingCore(string recordingId)
        {
            return TransferToRecordingCore(recordingId, "next-ship");
        }

        /// <summary>The camera hand-over to a mission recording, named by who asks (<c>next-ship</c>, <c>jump-follow</c>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TransferToRecordingCore(string recordingId, string via)
        {
            try
            {
                ParsekFlight flight = ParsekFlight.Instance;
                return flight != null && flight.StepRewatchMemberToRecording(recordingId, via);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Hand-over via=" + via + " threw " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static string ReadNextShipWatchedBody()
        {
            return WatchedBodyForTesting != null ? WatchedBodyForTesting() : ReadNextShipWatchedBodyCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadNextShipWatchedBodyCore()
        {
            try
            {
                return WatchedBodyName();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string FormatUTOrNone(double ut)
        {
            return RewatchEndApproach.HasEnd(ut) ? RewatchDecisions.FormatUT(ut) : "none";
        }

        private static void ResetNextShipFields()
        {
            nextShipPhase = RewatchNextShipPhase.None;
            nextShipTarget = default(RewatchNextShipCandidate);
            nextShipSource = null;
            nextShipFromRecordingId = null;
            nextShipFromLineId = null;
            nextShipFromEndUT = double.NaN;
            nextShipFromPickEndUT = double.NaN;
            nextShipCounted = 0.0;
            nextShipLastReal = 0f;
            nextShipCountingAt1x = false;
            nextShipShown = 0;
            nextShipWarpDrops = 0;
            nextShipPastEnd = false;
            nextShipQuiet = false;
            nextShipWaitStartReal = 0f;
            nextShipRekeyStartReal = 0f;
            nextShipRekeyReason = null;
        }

        /// <summary>The hand-over's state leaves with the visit.</summary>
        private static void ClearNextShip()
        {
            if (NextShipJumps > 0 || NextShipCountdowns > 0)
                ParsekLog.Info(Tag, string.Format(ic,
                    "NextShip visit summary countdowns={0} jumps={1}", NextShipCountdowns, NextShipJumps));
            ResetNextShipFields();
            nextShipAt1xSinceReal = float.NaN;
            nextShipEndDecidedKey = null;
            nextShipWaitLoggedKey = null;
            nextShipJumps = 0;
            nextShipCountdowns = 0;
        }

        private static void ResetNextShipTestSeams()
        {
            NextShipRowsForTesting = null;
            NextShipTransferForTesting = null;
            WatchedBodyForTesting = null;
        }
    }
}
