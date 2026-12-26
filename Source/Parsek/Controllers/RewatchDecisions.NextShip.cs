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
        /// <summary>
        /// The ship flies on its line at the clock, but its ghost is not built or not placed yet
        /// (the warp hide holds it back, or it was built this frame): a pick made now would read
        /// a flying ship as gone (<see cref="RewatchDecisions.JoinMemberLines"/>).
        /// </summary>
        internal bool GhostPending;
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
        /// <summary>Ships that could take the camera but whose ghost is not ready (<see cref="RewatchNextShipCandidate.GhostPending"/>); those with no ghost are in <see cref="SkippedNoGhost"/> too.</summary>
        internal int GhostsPending;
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
        /// <summary>A ship that could take the camera has no ghost yet: 1x first, then the pick (design 14.1 rule 2).</summary>
        WaitForGhosts,
    }

    /// <summary>What an approach's countdown does about the old line's end (design 14.1 rule 3).</summary>
    internal enum RewatchNextShipDeadline
    {
        /// <summary>The count runs on.</summary>
        None,
        /// <summary>The jump happens now, the count cut short, still at least 0.5 s before the old end.</summary>
        JumpNow,
        /// <summary>Too late for a jump that keeps the 0.5 s lead: the count runs on past the old end, with the old ship's real spawn held.</summary>
        PastEnd,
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

        /// <summary>
        /// The least game time before the old line's end the jump may land (handoff: the old
        /// ship's completion must not be the watched one when it turns real). A countdown that
        /// reaches <see cref="NextShipCutShortLeadSeconds"/> before the old end jumps at once; one
        /// that is already inside this lead counts on past the old end, and the old ship's real
        /// spawn waits for the jump (design 14.1 rule 3).
        /// </summary>
        internal const double NextShipMinJumpLeadSeconds = 0.5;

        /// <summary>
        /// Game seconds before the old line's end at which a countdown still running is cut short
        /// and jumps (a frame past the planned <see cref="NextShipJumpLeadSeconds"/> lead, so the
        /// count's own end normally comes first; still above <see cref="NextShipMinJumpLeadSeconds"/>).
        /// </summary>
        internal const double NextShipCutShortLeadSeconds = 0.75;

        /// <summary>
        /// Game seconds a picked ship must still fly past the later of the jump and the old line's
        /// end (owner item 7: a ship ending within the countdown, or at the same moment, is
        /// skipped; design 14.1 rule 2): one end countdown, so the new ship's own approach can
        /// still run its countdown after the camera lands on it.
        /// </summary>
        internal const double NextShipMinFlySeconds = EndCountdownSeconds;

        /// <summary>
        /// Real seconds at 1x the mission's ghosts get before a pick (design 14.1 rule 2): the end
        /// approach's own settle, so a decision it brought to 1x in time never waits, and one a
        /// time warp overshot waits for the ghosts the warp hide held back.
        /// </summary>
        internal const double NextShipGhostSettleRealSeconds = EndSettleRealSeconds;

        /// <summary>
        /// A next ship this close to the watched one takes the camera with no "Next:" text (owner
        /// 2026-12-26: the countdown is not needed where the change is smooth): both ships are in
        /// one view, as a lander and the rover it put down.
        /// </summary>
        internal const double NextShipQuietDistanceMeters = 250.0;

        /// <summary>
        /// Whether the hand-over to the picked ship shows no countdown text (pure): the old ship
        /// is still drawn (<paramref name="oldShipStillDrawn"/>, the end approach's pick; after an
        /// explosion the countdown stays, owner D6), and the new one is on the same body within
        /// <see cref="NextShipQuietDistanceMeters"/>. The timing does not change: the camera
        /// moves <see cref="NextShipJumpLeadSeconds"/> before the old ship's end either way.
        /// </summary>
        internal static bool IsQuietNextShip(bool oldShipStillDrawn, bool sameBody, double distanceMeters)
        {
            // A NaN distance fails the comparison.
            return oldShipStillDrawn && sameBody && distanceMeters <= NextShipQuietDistanceMeters;
        }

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
        internal const string NextShipWhyGhostsPending = "ghosts-not-built";

        /// <summary>
        /// Joins the live ghost rows with the mission's lines (pure): each row gets the line that
        /// holds its recording (its original-pass end and start), and whether that is the watched
        /// line. A row no line holds keeps NaN ends. With <paramref name="nowUT"/> known, a ship
        /// (not debris, not on the watched line) that is its started line's recording at the clock
        /// and has no ghost, or a ghost with no distance yet, is marked
        /// <see cref="RewatchNextShipCandidate.GhostPending"/>.
        /// </summary>
        internal static List<RewatchNextShipCandidate> JoinMemberLines(IList<RewatchNextShipCandidate> rows,
            IList<RewatchMemberLine> lines, string watchedLineId, string watchedRecordingId,
            double nowUT = double.NaN)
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
                r.GhostPending = line != null && !r.Debris && !r.OnWatchedLine && IsKnownUT(nowUT)
                    && (!r.HasGhost || double.IsNaN(r.Distance))
                    && RewatchJumpFollow.HasStarted(line, nowUT)
                    && string.Equals(RewatchJumpFollow.PieceAt(line, nowUT), r.RecordingId, StringComparison.Ordinal);
                result.Add(r);
            }
            return result;
        }

        /// <summary>
        /// The next ship (owner items 2, 4, 5, 7; D2, D3, D4): from the mission's rows, drop the
        /// watched line, debris, a ship with no drawn ghost, a ship whose line is unknown, and a
        /// ship that does not fly on for <see cref="NextShipMinFlySeconds"/> past the later of the
        /// jump (<c>now + countdownSeconds</c>) and the watched line's end
        /// (<paramref name="watchedEndUT"/>, or, when NaN, the latest known line end of the rows
        /// on the watched line): <see cref="NextShipFlyFloorUT"/>, read through
        /// <see cref="RewatchMissionOnly.IsCycleCandidate(bool, bool, bool, bool, double, double)"/>
        /// at that clock, so a loop repeat, a ship ending within the countdown and a ship ending
        /// with the watched one are all out. Of the rest, the closest on the watched ship's body;
        /// with none there, the closest anywhere (straight-line distance from the camera). Ties:
        /// the earlier line start, then the recording id. A parked ship that flies again later
        /// is a ship (its line has not ended).
        /// </summary>
        internal static RewatchNextShipPick PickNextShip(IList<RewatchNextShipCandidate> rows, string watchedBody,
            double countdownSeconds, double nowUT, double watchedEndUT = double.NaN)
        {
            var pick = new RewatchNextShipPick();
            if (double.IsNaN(countdownSeconds) || countdownSeconds < 0.0)
                countdownSeconds = 0.0;
            double clockAtJump = double.IsNaN(nowUT) ? double.NaN : nowUT + countdownSeconds;
            double watchedEnd = IsKnownUT(watchedEndUT) ? watchedEndUT : WatchedLineEndFromRows(rows);
            double floor = NextShipFlyFloorUT(clockAtJump, watchedEnd);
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
                if (r.GhostPending && IsKnownUT(r.LineEndUT) && RewatchMissionOnly.IsBeforeOriginalPassEnd(r.LineEndUT, floor))
                    pick.GhostsPending++;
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
                if (!RewatchMissionOnly.IsCycleCandidate(true, r.Debris, r.HasGhost, false, r.LineEndUT, floor))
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

        /// <summary>
        /// The UT a picked ship's original pass must end after (pure, design 14.1 rule 2): the
        /// later of the jump's clock and the watched line's end, plus <see cref="NextShipMinFlySeconds"/>;
        /// either unknown (NaN) is left out, both unknown gives NaN (no term, as an unknown end).
        /// </summary>
        internal static double NextShipFlyFloorUT(double clockAtJump, double watchedEndUT)
        {
            bool c = IsKnownUT(clockAtJump);
            bool w = IsKnownUT(watchedEndUT);
            if (!c && !w)
                return double.NaN;
            double basis = c && w ? Math.Max(clockAtJump, watchedEndUT) : (c ? clockAtJump : watchedEndUT);
            return basis + NextShipMinFlySeconds;
        }

        // The latest known line end of the rows on the watched line (NaN when none is known).
        private static double WatchedLineEndFromRows(IList<RewatchNextShipCandidate> rows)
        {
            double end = double.NaN;
            for (int i = 0; rows != null && i < rows.Count; i++)
                if (rows[i].OnWatchedLine && IsKnownUT(rows[i].LineEndUT)
                    && (double.IsNaN(end) || rows[i].LineEndUT > end))
                    end = rows[i].LineEndUT;
            return end;
        }

        private static bool IsKnownUT(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut);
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
        /// end); a ship that could take the camera but has no ghost yet is waited for at 1x
        /// (<paramref name="secondsAt1x"/> below <see cref="NextShipGhostSettleRealSeconds"/>; NaN:
        /// no wait); a picked ship counts down and jumps; no ship ends the rewatch.
        /// </summary>
        internal static RewatchLineEndDecision DecideLineEnd(bool explodingEnd, bool farWatchEnded,
            bool profileJumpRunning, IList<RewatchNextShipCandidate> rows, string watchedBody,
            double countdownSeconds, double nowUT, double watchedEndUT = double.NaN,
            double secondsAt1x = double.NaN)
        {
            var d = new RewatchLineEndDecision();
            d.Pick = PickNextShip(rows, watchedBody, countdownSeconds, nowUT, watchedEndUT);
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
            if (d.Pick.GhostsPending > 0 && secondsAt1x < NextShipGhostSettleRealSeconds)
            {
                d.Step = RewatchLineEndStep.WaitForGhosts;
                d.Why = NextShipWhyGhostsPending;
                return d;
            }
            d.Step = d.Pick.Found ? RewatchLineEndStep.CountdownThenJump : RewatchLineEndStep.EndRewatch;
            d.Why = d.Pick.Why;
            return d;
        }

        /// <summary>
        /// Another mission line may take the camera at the watched line's end (pure, from the
        /// Profile alone): its original pass ends after <c>watchedEndUT + </c><see cref="NextShipMinFlySeconds"/>,
        /// the pick's own floor (<see cref="NextShipFlyFloorUT"/>) at the decision point. Only
        /// then does the approach aim at the earlier decision point, so a mission with nothing
        /// flying on after the watched ship keeps today's countdown to the second.
        /// </summary>
        internal static bool HasPotentialNextShip(IList<RewatchMemberLine> lines, string watchedLineId, double watchedEndUT)
        {
            if (lines == null || double.IsNaN(watchedEndUT) || double.IsInfinity(watchedEndUT))
                return false;
            double after = watchedEndUT + NextShipMinFlySeconds;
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
        /// last number. A decision already inside <see cref="NextShipMinJumpLeadSeconds"/> of the
        /// old end, or past it, counts in full: the jump comes after the old end.
        /// </summary>
        internal static double NextShipInitialCountedSeconds(double secondsToOldEnd)
        {
            if (DecideNextShipDeadline(secondsToOldEnd) == RewatchNextShipDeadline.PastEnd
                || !IsKnownUT(secondsToOldEnd))
                return 0.0;
            double available = secondsToOldEnd - NextShipJumpLeadSeconds;
            double counted = EndCountdownSeconds - available;
            if (counted < 0.0)
                return 0.0;
            double max = EndCountdownSeconds - 1;
            return counted > max ? max : counted;
        }

        /// <summary>
        /// The jump's deadline in an approach's countdown (pure, design 14.1 rule 3): the old ship
        /// is still watched, and its completion must not come under the camera. With
        /// <paramref name="secondsToOldEnd"/> above <see cref="NextShipCutShortLeadSeconds"/> the
        /// count runs on; down to <see cref="NextShipMinJumpLeadSeconds"/> (inclusive) the jump
        /// happens now, the count cut short; below it (a late decision, a warp overshoot) no jump
        /// can land in time: the count runs on past the old end and the session holds the old
        /// ship's real spawn until the camera has left it (never the end: a ship still flies). An
        /// unknown end (NaN, the far watch's end: the old ship has gone) has no deadline.
        /// </summary>
        internal static RewatchNextShipDeadline DecideNextShipDeadline(double secondsToOldEnd)
        {
            if (!IsKnownUT(secondsToOldEnd) || secondsToOldEnd > NextShipCutShortLeadSeconds)
                return RewatchNextShipDeadline.None;
            return secondsToOldEnd >= NextShipMinJumpLeadSeconds
                ? RewatchNextShipDeadline.JumpNow
                : RewatchNextShipDeadline.PastEnd;
        }

        /// <summary>
        /// Why the next-ship hand-over to a recording is refused (pure, design 14.2), or null: the
        /// far watch is a Mission Rewatch's and the visit names its tree, the recording exists,
        /// belongs to that tree and has a drawn ghost. Whether watch mode still watches a ghost
        /// does not matter: after a crash the wreck hold's expiry has already exited the watch
        /// while the far watch stays in Following and holds the drone, and the jump enters the
        /// watch again on the new ship the way the visit's first entry does.
        /// </summary>
        internal static string NextShipTransferRefusal(bool rewatchFarWatch, string visitTreeId, bool recordingFound,
            string recordingTreeId, bool hasActiveGhost, bool coverageRetired)
        {
            if (!rewatchFarWatch || string.IsNullOrEmpty(visitTreeId))
                return NextShipRefusalNoVisit;
            if (!recordingFound)
                return NextShipRefusalNoRecording;
            if (!RewatchMissionOnly.IsMember(visitTreeId, recordingTreeId))
                return NextShipRefusalNotMember;
            if (!hasActiveGhost || coverageRetired)
                return NextShipRefusalNoDrawnGhost;
            return null;
        }

        internal const string NextShipRefusalNoVisit = "no-rewatch-visit";
        internal const string NextShipRefusalNoRecording = "no-recording";
        internal const string NextShipRefusalNotMember = "not-a-member";
        internal const string NextShipRefusalNoDrawnGhost = "no-drawn-ghost";
        internal const string NextShipRefusalEntryNotTaken = "entry-not-taken";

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
