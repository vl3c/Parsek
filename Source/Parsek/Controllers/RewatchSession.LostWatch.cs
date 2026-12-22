using System;

namespace Parsek
{
    /// <summary>
    /// A watch that was lost is not the ship's end (docs/dev/design-mission-rewatch.md 14.1 rule 8):
    /// when the far watch ends while the watched ship's line has another recording flying at the
    /// clock, the visit stays in Watching and the camera goes on to that recording. Only when the
    /// hand-over does not take within <see cref="LostWatchRealSeconds"/> does the end run as
    /// before.
    /// </summary>
    internal static partial class RewatchSession
    {
        /// <summary>Real seconds the lost watch is retried before the end runs.</summary>
        internal const double LostWatchRealSeconds = 5.0;
        internal const string LostWatchVia = "lost-watch";

        private static bool lostWatchActive;
        private static string lostWatchFromId;
        private static float lostWatchStartReal;
        private static float lostWatchLastAttemptReal = float.NaN;
        // The recording whose retries ran out: its next end request is the end.
        private static string lostWatchGaveUpId;

        /// <summary>The visit is finding the watched ship's flying recording again.</summary>
        internal static bool LostWatchActive => lostWatchActive;

        /// <summary>
        /// The watched line's recording flying at the clock when it is not the watched one, from
        /// the visit's cached Profile lines; null when the line is over, between two recordings or
        /// unknown.
        /// </summary>
        private static string FlyingPieceOfWatchedLine(string watchedId, double now)
        {
            if (string.IsNullOrEmpty(watchedId) || double.IsNaN(now))
                return null;
            RewatchMemberLine line = RewatchJumpRows.FindMemberLine(ReadWatchedLineEnd(watchedId).MemberLines, watchedId);
            string piece = RewatchJumpFollow.CoveringPieceAt(line, now);
            return string.Equals(piece, watchedId, StringComparison.Ordinal) ? null : piece;
        }

        /// <summary>
        /// The far watch's end in Watching (from <see cref="RequestEnd"/>, a state change only): held
        /// while the watched ship still flies in another recording of its line.
        /// </summary>
        private static bool HoldEndForLostWatch()
        {
            if (LostWatchActive)
                return true;
            string watched = ReadWatchedRecordingId();
            if (string.IsNullOrEmpty(watched) || string.Equals(watched, lostWatchGaveUpId, StringComparison.Ordinal))
                return false;
            double now = NowUT();
            string piece = FlyingPieceOfWatchedLine(watched, now);
            if (piece == null)
                return false;
            lostWatchActive = true;
            lostWatchFromId = watched;
            lostWatchStartReal = RealNow();
            lostWatchLastAttemptReal = float.NaN;
            ParsekLog.Info(Tag, string.Format(ic,
                "End request reason=MissionEnded held: the watch was lost but its ship still flies watched={0} flying={1} now={2}",
                watched, piece, RewatchDecisions.FormatUT(now)));
            return true;
        }

        /// <summary>One Watching Update of a lost watch; true while it owns the Update.</summary>
        private static bool TickLostWatch()
        {
            if (!LostWatchActive)
                return false;
            if (followActive || nextShipPhase != RewatchNextShipPhase.None)
            {
                ResetLostWatch();
                return false;
            }
            string watched = ReadWatchedRecordingId();
            float real = RealNow();
            double now = NowUT();
            if (!string.IsNullOrEmpty(watched) && !string.Equals(watched, lostWatchFromId, StringComparison.Ordinal))
            {
                ParsekLog.Info(Tag, string.Format(ic, "Lost watch found again from={0} to={1} now={2} realS={3}",
                    lostWatchFromId, watched, RewatchDecisions.FormatUT(now), (real - lostWatchStartReal).ToString("0.00", ic)));
                ResetLostWatch();
                return false;
            }
            string piece = FlyingPieceOfWatchedLine(lostWatchFromId, now);
            if (piece == null || real - lostWatchStartReal >= LostWatchRealSeconds)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Lost watch not found again from={0} flying={1} now={2} realS={3}: the end runs",
                    lostWatchFromId, piece ?? "(none)", RewatchDecisions.FormatUT(now),
                    (real - lostWatchStartReal).ToString("0.00", ic)));
                string from = lostWatchFromId;
                ResetLostWatch();
                lostWatchGaveUpId = from;
                RequestEnd(RewatchLeaveReason.MissionEnded);
                return true;
            }
            // Above the ghost hide no ghost but the watched one is built, and nothing is watched now.
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            if (!RewatchDecisions.IsWarpAt1x(rateIndex, rate))
            {
                ParsekLog.VerboseRateLimited(Tag, "lost-watch-warp",
                    "Lost watch: time warp to 1x from rate=" + rate.ToString("0.##", ic), 1.0);
                DropWarpTo1x();
            }
            if (!float.IsNaN(lostWatchLastAttemptReal)
                && real - lostWatchLastAttemptReal < RewatchJumpFollow.RetryRealSeconds)
                return true;
            lostWatchLastAttemptReal = real;
            bool took = NextShipTransferForTesting != null
                ? NextShipTransferForTesting(piece)
                : TransferToRecordingCore(piece, LostWatchVia);
            ParsekLog.Info(Tag, string.Format(ic, "Lost watch hand-over to={0} from={1} took={2} now={3}",
                piece, lostWatchFromId, took, RewatchDecisions.FormatUT(now)));
            return true;
        }

        private static void ResetLostWatch()
        {
            lostWatchActive = false;
            lostWatchFromId = null;
            lostWatchStartReal = 0f;
            lostWatchLastAttemptReal = float.NaN;
            lostWatchGaveUpId = null;
        }
    }
}
