using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the rival lane decided about one flight this frame.</summary>
    internal enum RivalLaneVerdict : byte
    {
        /// <summary>No frame has decided yet: the value of a fresh array.</summary>
        NotJudged = 0,
        /// <summary>Handed to the engine unskipped.</summary>
        Play,
        /// <summary>This install cannot draw the flight.</summary>
        Unplayable,
        /// <summary>The player hid this rival.</summary>
        Hidden,
        /// <summary>The clock is outside the time the flight can matter.</summary>
        Window,
        /// <summary>The clock is where the flight matters and its payload is not attached.</summary>
        Pending,
        /// <summary>The flight has no trustworthy place at this moment.</summary>
        NotDrawn,
    }

    /// <summary>
    /// The rival lane's per-frame decisions, pure over the flights and the clock: which flights the
    /// engine skips, and which payloads to open next. The engine learns only
    /// <see cref="GhostPlaybackSkipReason.HostFiltered"/>; the cause is logged here, when it changes.
    /// Nothing here allocates in a frame in which no verdict changes.
    /// </summary>
    internal static class RivalLaneFrame
    {
        /// <summary>
        /// Writes the engine flags of every flight. <paramref name="flags"/> and
        /// <paramref name="verdicts"/> have one entry per flight and are kept by the caller from frame
        /// to frame: <paramref name="verdicts"/> holds the frame before on entry, which is how a
        /// change is told from a repeat. <paramref name="leadSeconds"/> is game time.
        /// </summary>
        internal static void ComputeFlags(
            IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            TrajectoryPlaybackFlags[] flags, RivalLaneVerdict[] verdicts)
        {
            int firstJudged = 0;
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlight flight = flights[i];
                RivalLaneVerdict verdict = Judge(flight, ut, leadSeconds, isShown);
                if (verdicts[i] == RivalLaneVerdict.NotJudged)
                    firstJudged++;
                else if (verdicts[i] != verdict)
                    LogChange(flight, verdicts[i], verdict, ut);
                verdicts[i] = verdict;

                // The id is the playback id, which the engine compares with the trajectory's own.
                // The fields left at their default, each because of who reads it:
                // - needsSpawn: a rival never becomes a vessel.
                // - isMidChain, isChainLooping: read for a spawn, or by the own lane's policy, which
                //   holds and loops; this lane's policy does neither. A piece ends at its own end
                //   (chainEndUT) and the next piece is a flight of its own.
                // - isActiveChainMember, vesselPersistentId: nothing reads them.
                // - sessionSuppressed, sessionSuppressedRenderCarveOutEligible: the player's own
                //   Re-Fly replaces only rows of the player's own tree.
                // - anchorReFlyUnstable: no rival flight is placed beside a live vessel
                //   (a Relative section is refused at attach).
                // - isChainSeamSuccessor, isSeatDismountSuccessor: these are losses, not answers. The
                //   header names no previous piece, so the ghost that follows one is built over some
                //   frames and settles hidden first, as any new ghost does: a short blank at the seam,
                //   never a wrong picture. The camera hand-over they also serve needs a watched
                //   rival.
                bool skip = verdict != RivalLaneVerdict.Play;
                flags[i] = new TrajectoryPlaybackFlags
                {
                    skipGhost = skip,
                    skipReason = skip ? GhostPlaybackSkipReason.HostFiltered : GhostPlaybackSkipReason.None,
                    chainEndUT = flight.EndUT,
                    endIsLinkedOldTip = flight.Header.EndIsLinkedOldTip,
                    recordingId = flight.RecordingId,
                };
            }
            if (firstJudged > 0)
                LogFirstJudged(firstJudged, verdicts, flights.Count, ut);
        }

        /// <summary>
        /// Fills <paramref name="into"/> with at most <paramref name="max"/> flights whose payload is
        /// wanted now, the most urgent first: a flight already under way, then the one that starts
        /// soonest; equals keep their order in the list. The same test as the flags', so a flight that
        /// is hidden, unplayable or over is never opened.
        /// </summary>
        internal static void SelectOpens(
            IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            int max, List<RivalFlight> into)
        {
            into.Clear();
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlight flight = flights[i];
                if (Judge(flight, ut, leadSeconds, isShown) != RivalLaneVerdict.Pending)
                    continue;
                double wait = SecondsUntilStart(flight, ut);
                int at = into.Count;
                while (at > 0 && wait < SecondsUntilStart(into[at - 1], ut))
                    at--;
                if (at >= max)
                    continue;
                if (into.Count == max)
                    into.RemoveAt(max - 1);
                into.Insert(at, flight);
            }
        }

        /// <summary>
        /// Opens the most urgent flight, if one is wanted. One whose <paramref name="open"/> fails or
        /// throws is unplayable afterwards, so it never stands in the way of the flight behind it.
        /// </summary>
        /// <param name="scratch">Kept by the caller from frame to frame.</param>
        internal static void OpenNext(
            IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            List<RivalFlight> scratch, Func<RivalFlight, bool> open)
        {
            SelectOpens(flights, ut, leadSeconds, isShown, 1, scratch);
            if (scratch.Count == 0)
                return;
            RivalFlight flight = scratch[0];
            string failure = null;
            try
            {
                if (!open(flight))
                    failure = "payload";
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RivalFlight.LogTag, "open threw player=" + flight.Header.PlayerId
                    + " rec=" + flight.Header.RecordingId + " " + ParsekLog.DescribeException(ex));
                failure = "payload";
            }
            if (failure != null)
                flight.MarkUnplayable(failure);
        }

        private static double SecondsUntilStart(RivalFlight flight, double ut)
            => Math.Max(0.0, flight.StartUT - ut);

        private static RivalLaneVerdict Judge(
            RivalFlight flight, double ut, double leadSeconds, Func<string, bool> isShown)
        {
            if (!flight.Playable)
                return RivalLaneVerdict.Unplayable;
            if (!isShown(flight.Header.PlayerId))
                return RivalLaneVerdict.Hidden;
            if (ut < flight.StartUT - leadSeconds)
                return RivalLaneVerdict.Window;
            if (!flight.HasPayload)
                return ut > flight.EndUT ? RivalLaneVerdict.Window : RivalLaneVerdict.Pending;
            // An opened flight past its end stays with the engine: a skip there destroys the ghost
            // with no ending, so a rival that crashed would vanish instead of exploding and the
            // policy would never hear that the flight is over.
            return flight.IsNotDrawnAt(ut) ? RivalLaneVerdict.NotDrawn : RivalLaneVerdict.Play;
        }

        internal static string Token(RivalLaneVerdict verdict)
        {
            switch (verdict)
            {
                case RivalLaneVerdict.Play: return "play";
                case RivalLaneVerdict.Unplayable: return "unplayable";
                case RivalLaneVerdict.Hidden: return "hidden";
                case RivalLaneVerdict.Window: return "window";
                case RivalLaneVerdict.Pending: return "pending";
                case RivalLaneVerdict.NotDrawn: return "not-drawn";
                default: return "not-judged";
            }
        }

        private static void LogChange(RivalFlight flight, RivalLaneVerdict from, RivalLaneVerdict to, double ut)
            => ParsekLog.Verbose(RivalFlight.LogTag, "lane verdict player=" + flight.Header.PlayerId
                + " rec=" + flight.Header.RecordingId + " " + Token(from) + "->" + Token(to)
                + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture));

        private static void LogFirstJudged(int firstJudged, RivalLaneVerdict[] verdicts, int count, double ut)
        {
            var counts = new int[(int)RivalLaneVerdict.NotDrawn + 1];
            for (int i = 0; i < count; i++)
                counts[(int)verdicts[i]]++;
            var line = "lane verdicts: flights=" + count.ToString(CultureInfo.InvariantCulture)
                + " new=" + firstJudged.ToString(CultureInfo.InvariantCulture);
            for (RivalLaneVerdict v = RivalLaneVerdict.Play; v <= RivalLaneVerdict.NotDrawn; v++)
                line += " " + Token(v) + "=" + counts[(int)v].ToString(CultureInfo.InvariantCulture);
            ParsekLog.Verbose(RivalFlight.LogTag, line + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture));
        }
    }
}
