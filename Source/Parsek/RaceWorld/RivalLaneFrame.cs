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
        OutsideWindow,
        /// <summary>The clock is where the flight matters and its payload is not attached.</summary>
        Pending,
        /// <summary>The flight has no trustworthy place at this moment.</summary>
        NotDrawn,
        /// <summary>The flight is over and the player is not near what it left, whose payload is not attached.</summary>
        Far,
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
        /// How long before its start a flight is opened, in game seconds, and how much real time that
        /// leaves at the current warp: a flight's files are read over some frames, and the ghost is built
        /// after that.
        /// </summary>
        internal const double OpenLeadGameSeconds = 60.0;
        internal const double OpenLeadRealSeconds = 5.0;

        /// <summary>The lead for <see cref="ComputeFlags"/> and <see cref="SelectOpens"/> alike.</summary>
        internal static double OpenLeadSeconds(double warpRate)
            => OpenLeadGameSeconds + OpenLeadRealSeconds * Math.Max(1.0, warpRate);

        /// <summary>
        /// Writes the engine flags of every flight. <paramref name="flags"/> and
        /// <paramref name="verdicts"/> have one entry per flight and are kept by the caller from frame
        /// to frame: <paramref name="verdicts"/> holds the frame before on entry, which is how a
        /// change is told from a repeat. <paramref name="leadSeconds"/> is game time.
        /// </summary>
        /// <param name="isNear">Whether the player is near what a flight left; null in a scene that draws no
        /// ghosts, where nothing is opened for it.</param>
        internal static void ComputeFlags(
            IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            TrajectoryPlaybackFlags[] flags, RivalLaneVerdict[] verdicts, Func<RivalFlight, bool> isNear = null)
        {
            int firstJudged = 0;
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlight flight = flights[i];
                RivalLaneVerdict verdict = Judge(flight, ut, leadSeconds, isShown, isNear);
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
                // - seamSuccessors, seamUntilUT, seamWaitsForBuild: the same loss. They hold the ending
                //   ghost until the next piece is drawn, and the header names no next piece either.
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
        /// soonest, and what a flight left behind after both; equals keep their order in the list. The same
        /// test as the flags', so a flight that is hidden, unplayable or over is never opened.
        /// </summary>
        internal static void SelectOpens(
            IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            int max, List<RivalFlight> into, Func<RivalFlight, bool> isNear = null)
        {
            into.Clear();
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlight flight = flights[i];
                if (Judge(flight, ut, leadSeconds, isShown, isNear) != RivalLaneVerdict.Pending)
                    continue;
                // Its copy is made again, with the payload.
                if (flight.CopyOf != null && flight.CopyOf.HasPayload)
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

        private static double SecondsUntilStart(RivalFlight flight, double ut)
            => flight.IsLeftoverAt(ut) ? double.PositiveInfinity : Math.Max(0.0, flight.StartUT - ut);

        private static RivalLaneVerdict Judge(
            RivalFlight flight, double ut, double leadSeconds, Func<string, bool> isShown, Func<RivalFlight, bool> isNear)
        {
            if (!flight.Playable)
                return RivalLaneVerdict.Unplayable;
            if (!isShown(flight.Header.PlayerId))
                return RivalLaneVerdict.Hidden;
            if (ut < flight.StartUT - leadSeconds)
                return RivalLaneVerdict.OutsideWindow;
            if (!flight.HasPayload)
                return ut > flight.EndUT ? RivalLaneVerdict.OutsideWindow
                    : flight.IsLeftoverAt(ut) && (isNear == null || !isNear(flight)) ? RivalLaneVerdict.Far
                    : RivalLaneVerdict.Pending;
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
                case RivalLaneVerdict.OutsideWindow: return "window";
                case RivalLaneVerdict.Pending: return "pending";
                case RivalLaneVerdict.NotDrawn: return "not-drawn";
                case RivalLaneVerdict.Far: return "far";
                default: return "not-judged";
            }
        }

        private static void LogChange(RivalFlight flight, RivalLaneVerdict from, RivalLaneVerdict to, double ut)
        {
            string line = "lane verdict player=" + flight.Header.PlayerId
                + " rec=" + flight.Header.RecordingId + " " + Token(from) + "->" + Token(to)
                + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture);
            // A loop changes with every launch, which a fast clock has many of in a second.
            if (flight.CopyOf != null)
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "verdict-" + flight.RecordingId, line, 1.0);
            else
                ParsekLog.Verbose(RivalFlight.LogTag, line);
        }

        private static void LogFirstJudged(int firstJudged, RivalLaneVerdict[] verdicts, int count, double ut)
        {
            var counts = new int[(int)RivalLaneVerdict.Far + 1];
            for (int i = 0; i < count; i++)
                counts[(int)verdicts[i]]++;
            var line = "lane verdicts: flights=" + count.ToString(CultureInfo.InvariantCulture)
                + " new=" + firstJudged.ToString(CultureInfo.InvariantCulture);
            for (RivalLaneVerdict v = RivalLaneVerdict.Play; v <= RivalLaneVerdict.Far; v++)
                line += " " + Token(v) + "=" + counts[(int)v].ToString(CultureInfo.InvariantCulture);
            ParsekLog.Verbose(RivalFlight.LogTag, line + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Opens the flights of a scene one after the other, one step of one flight a frame. A flight that is
    /// being opened is finished before the next is chosen, also when the clock or the player has made it
    /// less urgent since. What is half done goes with the queue.
    /// </summary>
    internal sealed class RivalOpenQueue
    {
        /// <summary>
        /// The most flights one scene opens. A payload stays until the scene ends, so a made-up rival with
        /// thousands of flights at one date could fill the memory.
        /// </summary>
        internal const int MaxOpensPerScene = 300;

        private readonly Func<RivalFlight, Func<bool>> begin;
        private readonly List<RivalFlight> next = new List<RivalFlight>(1);
        private RivalFlight opening;
        private Func<bool> step;
        private bool capLogged;

        /// <summary>How many flights were begun.</summary>
        internal int Opened { get; private set; }

        /// <summary>The last frame had no flight to open, or was past what a scene opens.</summary>
        internal bool Idle { get; private set; }

        /// <param name="begin">Starts to open a flight and returns its steps, one per call, which answer
        /// whether there is another. The last one leaves the flight with its payload or unplayable.</param>
        internal RivalOpenQueue(Func<RivalFlight, Func<bool>> begin)
        {
            this.begin = begin;
        }

        /// <summary>
        /// One frame. A flight whose opening throws, or ends with the flight still wanted, is unplayable
        /// afterwards, so it never stands in the way of the flight behind it.
        /// </summary>
        /// <param name="isNear">As for <see cref="RivalLaneFrame.ComputeFlags"/>.</param>
        internal void Tick(IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            Func<RivalFlight, bool> isNear = null)
        {
            Idle = opening == null && !Choose(flights, ut, leadSeconds, isShown, isNear);
            if (Idle)
                return;
            bool more = false;
            try
            {
                if (step == null)
                    step = begin(opening);
                more = step();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RivalFlight.LogTag, "open threw player=" + opening.Header.PlayerId
                    + " rec=" + opening.Header.RecordingId + " " + ParsekLog.DescribeException(ex));
            }
            if (more)
                return;
            // Nothing for one that has its payload or a reason of its own.
            opening.MarkUnplayable("payload");
            opening = null;
            step = null;
        }

        private bool Choose(IReadOnlyList<RivalFlight> flights, double ut, double leadSeconds, Func<string, bool> isShown,
            Func<RivalFlight, bool> isNear)
        {
            RivalLaneFrame.SelectOpens(flights, ut, leadSeconds, isShown, 1, next, isNear);
            if (next.Count == 0)
                return false;
            if (Opened == MaxOpensPerScene)
            {
                if (!capLogged)
                    ParsekLog.Warn(RivalFlight.LogTag, "no more flights are opened in this scene: opened="
                        + Opened.ToString(CultureInfo.InvariantCulture));
                capLogged = true;
                return false;
            }
            Opened++;
            opening = next[0].CopyOf ?? next[0];
            ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "opening player={0} rec={1} startUT={2:F2} ut={3:F2} lead={4:F0} opened={5}", opening.Header.PlayerId,
                opening.Header.RecordingId, opening.StartUT, ut, leadSeconds, Opened));
            return true;
        }
    }
}
