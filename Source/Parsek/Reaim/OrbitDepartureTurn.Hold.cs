using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// Where a re-aimed unit waits out its early launches, turned or not (plan
    /// docs/dev/plans/plan-reaim-departure-restitch.md section 7). Until the wait starts recorded
    /// latitudes and longitudes are on the orbits the window draws; once it is over the planet has turned
    /// on by the whole advance and they are not. The wait therefore has to come after the last sample any
    /// recording of the unit is drawn from at the launch planet, and while the ship is on an orbit.
    /// </summary>
    internal static partial class OrbitDepartureTurn
    {
        /// <summary>Something recorded over the ground plays right up to the ship's exit, so there is
        /// no stretch of orbit after it to wait on: the wait would draw it off the turned orbits.</summary>
        internal const string ReasonNoCoastBeforeExit = "no-coast-before-exit";

        /// <summary>
        /// How far before the recorded sphere exit the wait stands where the coast is long enough,
        /// seconds. A clock standing at the exit itself reads as the Sun leg (legs are half-open), which
        /// is drawn where the planet will be at the departure: the ship would leave the planet when the
        /// wait starts. A minute, not a millisecond: the map refreshes a ghost's live orbit window at
        /// most 30 game seconds apart (<c>ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick</c>),
        /// and a clock standing closer than that to the leg's end has its line and icon blanked as past
        /// the window between two refreshes under fast warp. A coast shorter than that is still waited
        /// on: that blink is a smaller fault than leaving the planet's edge by a jump.
        /// </summary>
        internal const double LaunchHoldLeadSeconds = 60.0;

        /// <summary>The least room between the wait and the last drawn sample before it, and between the
        /// wait and the leg's end.</summary>
        internal const double LaunchHoldMarginSeconds = 1.0;

        /// <summary>
        /// The recorded UT every window of the unit waits at: <see cref="LaunchHoldLeadSeconds"/>
        /// before the exit, or later where data the planet carries plays inside that minute
        /// (<see cref="LaunchHoldMarginSeconds"/> after it ends). NaN when nothing is left between that
        /// data and the exit, or no recorded orbit reaches it: a unit that may not turn then waits on the
        /// exit itself. <paramref name="latest"/> names the recording whose data ends last. Pure.
        /// </summary>
        internal static double LaunchHoldUT(in EligibilityInputs i, out string latest)
        {
            latest = i.TransferMember?.RecordingId;
            double exit = i.RecordedSoiExitUT;
            double from = LastCoastStartUT(i.TransferMember?.OrbitSegments, i.LaunchBody, exit, out double end);
            if (double.IsNaN(from))
                return double.NaN;
            from = Math.Max(from, i.SpanStartUT);
            foreach (IReadOnlyList<Recording> list in new[] { i.Members, i.LoopRiders })
                for (int k = 0; list != null && k < list.Count; k++)
                {
                    // The transfer member's own samples inside its coast are never drawn: its window's
                    // orbit covers them (ReaimedTrajectory.DrawnSourceAt).
                    if (list[k] == null || ReferenceEquals(list[k], i.TransferMember))
                        continue;
                    double last = LastPlanetCarriedUT(list[k], i.LaunchBody, exit, i.ReferenceBodyOf);
                    if (!(last > from))
                        continue;
                    from = last;
                    latest = list[k].RecordingId;
                }
            double hold = Math.Max(Math.Min(exit - LaunchHoldLeadSeconds, end - LaunchHoldMarginSeconds),
                from + LaunchHoldMarginSeconds);
            return hold <= end - LaunchHoldMarginSeconds ? hold : double.NaN;
        }

        /// <summary>
        /// Where the unbroken stretch of launch-planet orbits that reaches the exit begins, as the
        /// window's assembled segments cover it: same-orbit fragments are joined over the samples between
        /// them (<see cref="TrajectoryMath.CoalesceSameOrbitFragments"/>, what
        /// <see cref="ReaimSegmentAssembler.ReplaceHeliocentricLeg"/> hands out), and touching orbits
        /// follow each other with no hole. <paramref name="endUT"/> is its end, at most the exit. NaN
        /// when no recorded orbit reaches the exit. Pure.
        /// </summary>
        internal static double LastCoastStartUT(
            IReadOnlyList<OrbitSegment> recorded, string launchBody, double exitUT, out double endUT)
        {
            endUT = double.NaN;
            var legs = new List<OrbitSegment>();
            for (int s = 0; recorded != null && s < recorded.Count; s++)
                if (recorded[s].startUT < exitUT)
                    legs.Add(recorded[s]);
            legs.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            legs = TrajectoryMath.CoalesceSameOrbitFragments(legs);
            double start = double.NaN;
            for (int s = legs.Count - 1; s >= 0; s--)
            {
                bool atLaunch = string.Equals(legs[s].bodyName, launchBody, StringComparison.Ordinal);
                if (double.IsNaN(start))
                {
                    if (!atLaunch || legs[s].isPredicted || legs[s].endUT < exitUT - ExitSlackSeconds)
                        continue;
                    endUT = Math.Min(legs[s].endUT, exitUT);
                }
                else if (!atLaunch || legs[s].endUT < start)
                    break;
                start = legs[s].startUT;
            }
            return start;
        }

        // The last instant before the exit at which r changes to or from something the launch planet
        // carries: a section other than an orbit checkpoint, a predicted fall to the ground (the playback
        // turns it with the planet, owner ruling R4b), or, without sections, its points. Negative infinity
        // for none. A stretch that runs on past the exit counts from its start: its end is off the orbit
        // after it wherever the wait stands, and DecideEligibility declines a turn over it before asking.
        private static double LastPlanetCarriedUT(Recording r, string launch, double exit, Func<string, string> refOf)
        {
            double last = double.NegativeInfinity;
            double Before(double startUT, double endUT)
                => endUT <= exit + ExitSlackSeconds ? endUT : startUT < exit ? startUT : double.NegativeInfinity;
            string tail = OrbitArrivalTurn.GroundTailBody(r.TerminalStateValue, r.OrbitSegments);
            if (tail != null && OrbitArrivalTurn.InDestinationSystem(tail, launch, refOf))
                for (int s = 0; s < r.OrbitSegments.Count; s++)
                    if (OrbitArrivalTurn.IsGroundTailSegment(r.OrbitSegments[s], tail))
                        last = Math.Max(last, Before(r.OrbitSegments[s].startUT, r.OrbitSegments[s].endUT));
            if (r.TrackSections == null || r.TrackSections.Count == 0)
            {
                for (int p = 0; r.Points != null && p < r.Points.Count; p++)
                    if (OrbitArrivalTurn.InDestinationSystem(r.Points[p].bodyName, launch, refOf))
                        last = Math.Max(last, Before(r.Points[p].ut, r.Points[p].ut));
                return last;
            }
            for (int t = 0; t < r.TrackSections.Count; t++)
                if (r.TrackSections[t].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                    && SectionIsAt(r.TrackSections[t], launch, refOf))
                    last = Math.Max(last, Before(r.TrackSections[t].startUT, r.TrackSections[t].endUT));
            return last;
        }
    }
}
