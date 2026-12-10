using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// One ship the next-ship pick weighs (docs/dev/design-mission-rewatch.md 14): a recording
    /// of the rewatched mission with its live ghost facts and its line's original pass. Plain
    /// values, so the pick is pure.
    /// </summary>
    internal struct RewatchNextShipCandidate
    {
        internal string RecordingId;
        internal string Name;
        /// <summary>The body the ghost is at (the watched ship's body when the ghost is on it).</summary>
        internal string Body;
        /// <summary>Straight-line metres from the camera (the drone stands at the watched ship); NaN when unknown.</summary>
        internal double Distance;
        /// <summary>The end of the recording's line's original pass (the Profile line's end); NaN when no line holds it.</summary>
        internal double LineEndUT;
        internal double LineStartUT;
        internal string LineId;
        internal bool Debris;
        /// <summary>A live, drawn ghost (a playback state whose coverage is not retired).</summary>
        internal bool HasGhost;
        /// <summary>The recording flies on the watched line (the ship whose end is being decided).</summary>
        internal bool OnWatchedLine;
    }

    /// <summary>The next-ship pick and why (design 14).</summary>
    internal struct RewatchNextShipPick
    {
        internal bool Found;
        internal RewatchNextShipCandidate Target;
        internal bool SameBody;
        /// <summary>Rows weighed (every member row, the watched line's included).</summary>
        internal int Candidates;
        internal int SkippedWatched;
        internal int SkippedDebris;
        internal int SkippedNoGhost;
        internal int SkippedNoLineEnd;
        internal int SkippedEndsSoon;
        /// <summary><c>same-body</c>, <c>closest-anywhere</c>, or why none: <c>no-other-vessel</c>, <c>only-debris</c>, <c>none-flying</c>.</summary>
        internal string Why;
    }

    /// <summary>What the end of the watched line does (design 14).</summary>
    internal enum RewatchLineEndStep
    {
        /// <summary>No mission ship flies on: the normal end countdown, back to the Space Center.</summary>
        EndRewatch,
        /// <summary>Count "Next: &lt;ship&gt; in N", then move the camera to the picked ship.</summary>
        CountdownThenJump,
        /// <summary>The watched line ends in an explosion that has not played yet: the far watch's end after the wreck hold decides.</summary>
        WaitForExplosion,
    }

    /// <summary>The line-end decision with its pick.</summary>
    internal struct RewatchLineEndDecision
    {
        internal RewatchLineEndStep Step;
        internal RewatchNextShipPick Pick;
        internal string Why;
    }

    /// <summary>
    /// The end of the whole mission (owner interview 2026-12-10, items 1 to 7 and D2 to D6;
    /// docs/dev/design-mission-rewatch.md 14), pure: when the watched ship's line ends, the
    /// rewatch moves the camera to the closest mission ship still flying (same planet first,
    /// else the closest anywhere, debris never, a ship that ends within the countdown never, a
    /// loop repeat never) after a countdown naming it, and ends only when no such ship is left.
    /// </summary>
    internal static partial class RewatchDecisions
    {
        /// <summary>
        /// Game seconds before the old line's end the camera lands on the next ship: the old
        /// ship's completion is then no longer the watched one, so its real spawn ends nothing
        /// (handoff: at least 0.5 s).
        /// </summary>
        internal const double NextShipJumpLeadSeconds = 1.0;

        /// <summary>Real seconds the session waits for the far watch to follow a jump (or a player's step) before giving up.</summary>
        internal const double NextShipRekeyTimeoutRealSeconds = 3.0;

        /// <summary>Why tokens.</summary>
        internal const string NextShipWhySameBody = "same-body";
        internal const string NextShipWhyClosestAnywhere = "closest-anywhere";
        internal const string NextShipWhyNoOtherVessel = "no-other-vessel";
        internal const string NextShipWhyOnlyDebris = "only-debris";
        internal const string NextShipWhyNoneFlying = "none-flying";
        internal const string NextShipWhyExplosionFirst = "explosion-first";
        internal const string NextShipWhyProfileJump = "profile-jump-running";

        /// <summary>
        /// Joins the live ghost rows with the mission's lines (pure): each row gets the line that
        /// holds its recording (its original-pass end and start), and whether that is the watched
        /// line. A row no line holds keeps NaN ends.
        /// </summary>
        internal static List<RewatchNextShipCandidate> JoinMemberLines(IList<RewatchNextShipCandidate> rows,
            IList<RewatchMemberLine> lines, string watchedLineId, string watchedRecordingId)
        {
            var result = new List<RewatchNextShipCandidate>();
            if (rows == null)
                return result;
            for (int i = 0; i < rows.Count; i++)
            {
                RewatchNextShipCandidate r = rows[i];
                RewatchMemberLine line = RewatchJumpRows.FindMemberLine(lines, r.RecordingId);
                if (line != null)
                {
                    r.LineId = line.LineId;
                    r.LineEndUT = line.EndUT;
                    r.LineStartUT = line.StartUT;
                }
                else
                {
                    r.LineId = null;
                    r.LineEndUT = double.NaN;
                    r.LineStartUT = double.NaN;
                }
                r.OnWatchedLine = (watchedLineId != null && string.Equals(r.LineId, watchedLineId, StringComparison.Ordinal))
                    || (watchedRecordingId != null && string.Equals(r.RecordingId, watchedRecordingId, StringComparison.Ordinal));
                result.Add(r);
            }
            return result;
        }

        /// <summary>
        /// The next ship (owner items 2, 4, 5, 7; D2, D3, D4): from the mission's rows, drop the
        /// watched line, debris, a ship with no drawn ghost, a ship whose line is unknown, and a
        /// ship whose original pass ends at or before the countdown's end (<c>now +
        /// countdownSeconds</c>, read through <see cref="RewatchMissionOnly.IsCycleCandidate(bool, bool, bool, bool, double, double)"/>
        /// at that clock, so a loop repeat and a ship about to end are both out). Of the rest, the
        /// closest on the watched ship's body; with none there, the closest anywhere (straight-line
        /// distance from the camera). Ties: the earlier line start, then the recording id. A
        /// parked ship that flies again later is a ship (its line has not ended).
        /// </summary>
        internal static RewatchNextShipPick PickNextShip(IList<RewatchNextShipCandidate> rows, string watchedBody,
            double countdownSeconds, double nowUT)
        {
            var pick = new RewatchNextShipPick();
            if (double.IsNaN(countdownSeconds) || countdownSeconds < 0.0)
                countdownSeconds = 0.0;
            double clockAtJump = double.IsNaN(nowUT) ? double.NaN : nowUT + countdownSeconds;
            int others = 0;
            bool found = false;
            bool foundSame = false;
            RewatchNextShipCandidate best = default(RewatchNextShipCandidate);
            for (int i = 0; rows != null && i < rows.Count; i++)
            {
                RewatchNextShipCandidate r = rows[i];
                pick.Candidates++;
                if (r.OnWatchedLine)
                {
                    pick.SkippedWatched++;
                    continue;
                }
                others++;
                if (r.Debris)
                {
                    pick.SkippedDebris++;
                    continue;
                }
                if (!r.HasGhost)
                {
                    pick.SkippedNoGhost++;
                    continue;
                }
                if (double.IsNaN(r.LineEndUT) || double.IsInfinity(r.LineEndUT))
                {
                    pick.SkippedNoLineEnd++;
                    continue;
                }
                if (!RewatchMissionOnly.IsCycleCandidate(true, r.Debris, r.HasGhost, false, r.LineEndUT, clockAtJump))
                {
                    pick.SkippedEndsSoon++;
                    continue;
                }
                bool same = !string.IsNullOrEmpty(watchedBody)
                    && string.Equals(r.Body, watchedBody, StringComparison.Ordinal);
                if (!found || (same && !foundSame) || (same == foundSame && CompareCandidates(r, best) < 0))
                {
                    best = r;
                    found = true;
                    foundSame = same;
                }
            }
            pick.Found = found;
            if (found)
            {
                pick.Target = best;
                pick.SameBody = foundSame;
                pick.Why = foundSame ? NextShipWhySameBody : NextShipWhyClosestAnywhere;
            }
            else if (others == 0)
                pick.Why = NextShipWhyNoOtherVessel;
            else if (pick.SkippedDebris == others)
                pick.Why = NextShipWhyOnlyDebris;
            else
                pick.Why = NextShipWhyNoneFlying;
            return pick;
        }

        /// <summary>Distance (unknown last), then the earlier line start (unknown last), then the recording id.</summary>
        internal static int CompareCandidates(RewatchNextShipCandidate a, RewatchNextShipCandidate b)
        {
            int c = CompareUnknownLast(a.Distance, b.Distance);
            if (c != 0)
                return c;
            c = CompareUnknownLast(a.LineStartUT, b.LineStartUT);
            if (c != 0)
                return c;
            return string.CompareOrdinal(a.RecordingId ?? "", b.RecordingId ?? "");
        }

        private static int CompareUnknownLast(double a, double b)
        {
            bool ua = double.IsNaN(a);
            bool ub = double.IsNaN(b);
            if (ua || ub)
                return ua == ub ? 0 : (ua ? 1 : -1);
            return a.CompareTo(b);
        }

        /// <summary>
        /// The watched line's end (design 14): a line ending in an explosion the far watch has not
        /// reported yet waits for it (owner item 1: the countdown starts after the explosion, D6:
        /// the 5 s wreck hold); while a Profile jump runs no jump countdown starts (S10: today's
        /// end); a picked ship counts down and jumps; no ship ends the rewatch.
        /// </summary>
        internal static RewatchLineEndDecision DecideLineEnd(bool explodingEnd, bool farWatchEnded,
            bool profileJumpRunning, IList<RewatchNextShipCandidate> rows, string watchedBody,
            double countdownSeconds, double nowUT)
        {
            var d = new RewatchLineEndDecision();
            d.Pick = PickNextShip(rows, watchedBody, countdownSeconds, nowUT);
            if (explodingEnd && !farWatchEnded)
            {
                d.Step = RewatchLineEndStep.WaitForExplosion;
                d.Why = NextShipWhyExplosionFirst;
                return d;
            }
            if (profileJumpRunning)
            {
                d.Step = RewatchLineEndStep.EndRewatch;
                d.Why = NextShipWhyProfileJump;
                return d;
            }
            d.Step = d.Pick.Found ? RewatchLineEndStep.CountdownThenJump : RewatchLineEndStep.EndRewatch;
            d.Why = d.Pick.Why;
            return d;
        }

        /// <summary>
        /// Another mission line still flies past the watched line's decision point (pure, from the
        /// Profile alone): its original pass ends after <c>watchedEndUT - </c><see cref="NextShipJumpLeadSeconds"/>.
        /// Only then does the approach aim at the earlier decision point, so a mission with
        /// nothing after the watched ship keeps today's countdown to the second.
        /// </summary>
        internal static bool HasPotentialNextShip(IList<RewatchMemberLine> lines, string watchedLineId, double watchedEndUT)
        {
            if (lines == null || double.IsNaN(watchedEndUT) || double.IsInfinity(watchedEndUT))
                return false;
            double after = watchedEndUT - NextShipJumpLeadSeconds;
            for (int i = 0; i < lines.Count; i++)
            {
                RewatchMemberLine l = lines[i];
                if (l == null || string.Equals(l.LineId, watchedLineId, StringComparison.Ordinal))
                    continue;
                if (!double.IsNaN(l.EndUT) && !double.IsInfinity(l.EndUT) && l.EndUT > after)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The end UT the approach counts toward: the line's end, or, when another ship may take
        /// the camera, <see cref="NextShipJumpLeadSeconds"/> before it, so the countdown that
        /// starts <see cref="EndCountdownSeconds"/> before that lands the jump before the old
        /// ship's end.
        /// </summary>
        internal static double ApproachEndUT(double lineEndUT, bool potentialNextShip)
        {
            return potentialNextShip ? lineEndUT - NextShipJumpLeadSeconds : lineEndUT;
        }

        /// <summary>
        /// The seconds a jump countdown starts counted (pure): 0 when the old ship has ended or its
        /// end is unknown (<paramref name="secondsToOldEnd"/> NaN or infinite), else as many as
        /// make the jump land <see cref="NextShipJumpLeadSeconds"/> before the old end (an
        /// overshoot past the decision point shows fewer numbers), never more than leaves the
        /// last number.
        /// </summary>
        internal static double NextShipInitialCountedSeconds(double secondsToOldEnd)
        {
            if (double.IsNaN(secondsToOldEnd) || double.IsInfinity(secondsToOldEnd))
                return 0.0;
            double available = secondsToOldEnd - NextShipJumpLeadSeconds;
            double counted = EndCountdownSeconds - available;
            if (counted < 0.0)
                return 0.0;
            double max = EndCountdownSeconds - 1;
            return counted > max ? max : counted;
        }

        /// <summary>The jump countdown's on-screen text: one message, replaced each second (design 14).</summary>
        internal static string NextShipCountdownText(string shipName, int number)
        {
            return "Next: " + (string.IsNullOrEmpty(shipName) ? "next vessel" : shipName) + " in "
                + number.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The pick's skip counts for a log line: <c>watched=a debris=b noGhost=c noLineEnd=d endsSoon=e</c>.</summary>
        internal static string FormatNextShipSkips(RewatchNextShipPick pick)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("watched=").Append(pick.SkippedWatched.ToString(ic));
            sb.Append(" debris=").Append(pick.SkippedDebris.ToString(ic));
            sb.Append(" noGhost=").Append(pick.SkippedNoGhost.ToString(ic));
            sb.Append(" noLineEnd=").Append(pick.SkippedNoLineEnd.ToString(ic));
            sb.Append(" endsSoon=").Append(pick.SkippedEndsSoon.ToString(ic));
            return sb.ToString();
        }

        /// <summary>
        /// The Watching box's hint while the approach holds the warp (design 11.21, 14): as
        /// <see cref="OverlayHint(bool, double)"/>, but when another ship takes the camera at
        /// the watched ship's end it says <c>warp held: next vessel in N s  |  Esc leave</c>.
        /// </summary>
        internal static string OverlayHint(bool warpHeld, double secondsToEnd, bool nextVessel)
        {
            string hint = OverlayHint(warpHeld, secondsToEnd);
            if (!nextVessel || ReferenceEquals(hint, OverlayHintText))
                return hint;
            return hint.Replace("warp held: mission ends in ", "warp held: next vessel in ");
        }
    }
}
