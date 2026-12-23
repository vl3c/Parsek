using System;
using System.Globalization;

namespace Parsek
{
    // The docked wait a round trip between two orbiting stations leaves out
    // (docs/dev/plans/plan-route-instant-docks.md step 3): the ship leaves the start station A,
    // docks at the destination B, waits there, flies back and docks at A. Whole laps of B keep
    // the ghost where it was, but the way back also needs A in place, so the laps left out are the
    // most that bring A back inside its tolerance at the return dock. A launch sits on A's own
    // grid, so the return error does not depend on which launch it is and one number, solved when
    // the schedule is built, holds for every launch.
    //
    // Nothing hands a stay in yet: with none, every schedule is what it was without this file.

    /// <summary>
    /// The one unbroken stretch on rails of a docked wait at a ladder's destination, in recorded
    /// UT. Unset (the default) leaves the run as recorded.
    /// </summary>
    internal struct StationLadderStay
    {
        /// <summary>The station the ship waits at.</summary>
        public uint StationPid;
        public double StartUT;
        public double EndUT;
        /// <summary>The measured lap of the docked pair on this stretch.</summary>
        public double LapSeconds;
        /// <summary>The recorded run's length.</summary>
        public double SpanSeconds;

        public bool IsSet => LapSeconds > 0.0;

        /// <summary>Whole laps the stretch holds; 0 when a value is unusable.</summary>
        public long RecordedLaps
        {
            get
            {
                double laps = Math.Floor((EndUT - StartUT) / LapSeconds + 1e-9);
                return IsSet && laps >= 1.0 && laps < 1e9 ? (long)laps : 0;
            }
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return StartUT.ToString("F2", ic) + ".." + EndUT.ToString("F2", ic)
                + " lap=" + LapSeconds.ToString("F2", ic) + "s recorded=" + RecordedLaps.ToString(ic);
        }
    }

    internal static partial class StationLadder
    {
        internal const string StayUnusable = "stay-unusable";
        internal const string StayNotAtDestination = "not-at-the-destination";
        internal const string StayOverlapsCoast = "overlaps-the-coast";
        internal const string StayDockInside = "dock-inside-the-stay";
        internal const string StayOtherStationAfter = "other-station-after";
        internal const string StayReturnNotTimed = "return-not-timed";
        internal const string StayNoLapFits = "no-lap-fits";

        // A dock this close to the stretch's edge is outside it.
        private const double StayEdgeSeconds = 1e-3;

        /// <summary>
        /// How many whole laps of <paramref name="stay"/> a run of <paramref name="input"/> leaves
        /// out: the most that keep the start station inside its tolerance at every later dock, the
        /// run flown with no extra laps. 0 with a <paramref name="reason"/> when none does or the
        /// stay cannot be judged: no later dock at the start station is timed (the way back would
        /// meet it anywhere), or a later dock is at another station (its lap says nothing about
        /// this one's, so stay and launch need one search). Pure.
        /// </summary>
        internal static long SolveStayLaps(StationLadderInput input, in StationLadderStay stay, out string reason)
        {
            reason = null;
            long most = stay.RecordedLaps;
            if (double.IsNaN(stay.StartUT) || double.IsInfinity(stay.StartUT) || !(stay.SpanSeconds > 0.0)
                || stay.EndUT - stay.StartUT >= stay.SpanSeconds)
                reason = StayUnusable;
            else if (input.Coast != null && input.Coast.EndUT > stay.StartUT + StayEdgeSeconds)
                reason = StayOverlapsCoast;
            if (reason != null)
                return 0;

            bool atDestination = false;
            int returns = 0;
            for (int j = 0; j < input.Strict.Length; j++)
            {
                StationLadderStrict s = input.Strict[j];
                if (s.DockUT <= stay.StartUT + StayEdgeSeconds)
                {
                    atDestination |= s.Role == StationRole.Destination && s.StationPid == stay.StationPid;
                    continue;
                }
                if (!(s.DockUT >= stay.EndUT - StayEdgeSeconds))
                    reason = StayDockInside; // a dock time that is not a number included
                else if (s.Role != StationRole.Return)
                    reason = StayOtherStationAfter;
                else
                    returns++;
                if (reason != null)
                    return 0;
            }
            if (!atDestination)
                reason = StayNotAtDestination;
            else if (returns == 0)
                reason = StayReturnNotTimed;
            if (reason != null)
                return 0;

            for (long n = most; n > 0; n--)
                if (StayLapsFit(input, stay, n))
                    return n;
            reason = StayNoLapFits;
            return 0;
        }

        private static bool StayLapsFit(StationLadderInput input, in StationLadderStay stay, long laps)
        {
            for (int j = 0; j < input.Strict.Length; j++)
            {
                StationLadderStrict s = input.Strict[j];
                if (s.DockUT <= stay.StartUT + StayEdgeSeconds)
                    continue;
                double err = MissionPeriodicity.SignedPhaseWrap(
                    s.BiasSeconds - input.OriginBiasSeconds - laps * stay.LapSeconds, s.PeriodSeconds);
                if (double.IsNaN(err) || Math.Abs(err) > s.ToleranceSeconds)
                    return false;
            }
            return true;
        }

        // Sets what the stay leaves out on the input: the laps, their seconds, and those seconds on
        // every strict station docked after the stay, whose dock comes that much earlier.
        private static void ApplyStay(StationLadderInput input, in StationLadderStay stay)
        {
            input.Stay = stay;
            input.StayLaps = SolveStayLaps(input, stay, out input.StayReason);
            input.StayCutSeconds = input.StayLaps * stay.LapSeconds;
            if (input.StayLaps == 0)
                return;
            for (int j = 0; j < input.Strict.Length; j++)
                if (input.Strict[j].DockUT > stay.StartUT + StayEdgeSeconds)
                    input.Strict[j].StayCutSeconds = input.StayCutSeconds;
        }
    }
}
