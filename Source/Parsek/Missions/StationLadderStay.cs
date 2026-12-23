using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The waits a round trip between two orbiting stations can change after its first dock
    // (docs/dev/plans/plan-one-wait-schedule.md, commit 3): the ship leaves the start station A,
    // docks at the destination B, waits there, flies back and docks at A. Whole laps docked at B
    // and whole laps of the coast back keep the ghost where it was, but the way back also needs A
    // in place, so every launch takes the soonest pass of A they reach.
    //
    // Only a supply route that goes back to its start station hands them in
    // (MissionLoopUnitBuilder.WayBack.cs); without them the ladder keeps its own scan.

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
        internal const string StayNoWholeLap = "no-whole-lap";
        internal const string StayNotAtDestination = "not-at-the-destination";
        internal const string StayOverlapsCoast = "overlaps-the-coast";
        internal const string StayDockInside = "dock-inside-the-stay";
        internal const string StayOtherStationAfter = "other-station-after";
        internal const string StayReturnNotTimed = "return-not-timed";

        /// <summary>The most whole laps a run stays docked beyond the recording.</summary>
        internal const long MaxExtraDockedLaps = 1024;

        // A dock this close to a stretch's edge is outside it.
        private const double StayEdgeSeconds = 1e-3;

        /// <summary>
        /// Why no lap of <paramref name="stay"/> can be changed, null when they can. Refused: no
        /// whole lap, no later dock at the start station is timed (the way back would meet it
        /// anywhere), a later dock at another station, or a wait at another station than the
        /// destination. Pure.
        /// </summary>
        internal static string RefuseStay(StationLadderInput input, in StationLadderStay stay)
        {
            if (!IsFinite(stay.StartUT) || !IsFinite(stay.EndUT) || !IsFinite(stay.LapSeconds) || !(stay.SpanSeconds > 0.0)
                || stay.EndUT - stay.StartUT >= stay.SpanSeconds)
                return StayUnusable;
            if (stay.RecordedLaps == 0)
                return StayNoWholeLap;
            if (input.Coast != null && input.Coast.EndUT > stay.StartUT + StayEdgeSeconds)
                return StayOverlapsCoast;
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
                    return StayDockInside; // a dock time that is not a number included
                if (s.Role != StationRole.Return)
                    return StayOtherStationAfter;
                returns++;
            }
            return !atDestination ? StayNotAtDestination : returns == 0 ? StayReturnNotTimed : null;
        }

        // The coast back is flown after the destination dock and the docked wait and before the
        // return dock, and nothing docks inside it.
        private static bool IsCoastBack(StationLadderInput input, StationLadderCoast back)
        {
            double after = input.Strict[0].DockUT;
            if (input.Coast != null)
                after = Math.Max(after, input.Coast.EndUT);
            for (int i = 0; i < input.Later.Length; i++)
                after = Math.Max(after, input.Later[i].EndUT);
            if (!(back.StartUT >= after - StayEdgeSeconds) || !(back.PeriodSeconds > 0.0) || back.MaxExtraLaps < back.MinExtraLaps)
                return false;
            for (int j = 1; j < input.Strict.Length; j++)
            {
                StationLadderStrict s = input.Strict[j];
                if (s.DockUT <= back.StartUT + StayEdgeSeconds)
                    continue;
                if (s.Role != StationRole.Return || !(s.DockUT >= back.EndUT - StayEdgeSeconds))
                    return false;
            }
            return true;
        }

        // Puts the places a run can wait at after its first dock on the input, in recorded order,
        // and tells every strict station how many of them lie before it. Whether the return dock is
        // timed is a live reading, so it takes no place away: a run under way still flies the waits
        // it was launched with; new launches then fly every place as recorded.
        private static void ApplyLaterPlaces(StationLadderInput input, in StationLadderStay stay, StationLadderCoast back)
        {
            var places = new List<LadderPlace>();
            if (stay.IsSet)
            {
                input.Stay = stay;
                input.StayReason = RefuseStay(input, stay);
                if (input.StayReason == null || input.StayReason == StayReturnNotTimed)
                    places.Add(new LadderPlace
                    {
                        Kind = WaitKind.DockedLaps, StartUT = stay.StartUT, EndUT = stay.EndUT, LapSeconds = stay.LapSeconds,
                        RecordedLaps = stay.RecordedLaps, MinSteps = -stay.RecordedLaps, MaxSteps = MaxExtraDockedLaps,
                        HoldUT = double.NaN,
                    });
                input.Later = places.ToArray();
            }
            if (back != null && IsCoastBack(input, back))
                places.Add(new LadderPlace
                {
                    Kind = WaitKind.CoastLaps, StartUT = back.StartUT, EndUT = back.EndUT, LapSeconds = back.PeriodSeconds,
                    RecordedLaps = back.RecordedLaps, MinSteps = back.MinExtraLaps, MaxSteps = back.MaxExtraLaps,
                    HoldUT = back.HoldUT,
                });
            input.Later = places.ToArray();
            if (places.Count == 0)
                return;
            input.SpanSeconds = stay.IsSet && stay.SpanSeconds > 0.0 ? stay.SpanSeconds : back.SpanSeconds;
            for (int j = 0; j < input.Strict.Length; j++)
                for (int i = 0; i < places.Count; i++)
                    if (input.Strict[j].DockUT > places[i].StartUT + StayEdgeSeconds)
                    {
                        input.Strict[j].LaterPlaces = i + 1;
                        input.SearchesLater = true;
                    }
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
