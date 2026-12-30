using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The waits a run between orbiting stations can change after its first dock
    // (docs/dev/plans/plan-one-wait-schedule.md 4.2 and 4.4): the ship leaves the start station A,
    // docks at the destination B, waits there, flies back to A or on to one more station C and
    // docks there. Whole laps docked at B and whole laps of the coast after it keep the ghost where
    // it was, but the leg also needs its station in place, so every launch takes the soonest pass
    // of it they reach.
    //
    // Only a supply route of one of those two shapes hands them in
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
        /// <summary>Where the clock waits while the docked pair flies extra laps of a stay with no
        /// whole recorded lap to repeat, inside the stretch; 0 for none (such a stay is then flown
        /// as recorded). Not read when a whole lap was recorded.</summary>
        public double HoldUT;

        /// <summary>
        /// This wait in laps of the station as it goes round now. The leg after it starts from the recorded place, so
        /// the extra laps have to bring the live station back there, and a push changes how long one takes. A push too
        /// small to move the station by a few metres a lap leaves the recorded lap, which the stay was measured in. Pure.
        /// </summary>
        internal StationLadderStay WithLapOf(in StationLockResult station)
        {
            StationLadderStay stay = this;
            if (IsSet && station.State == StationLockState.Locked && !station.AsRecorded
                && Math.Abs(station.Match.PeriodSeconds - LapSeconds) > LeastLapChangeSeconds)
                stay.LapSeconds = station.Match.PeriodSeconds;
            return stay;
        }

        private const double LeastLapChangeSeconds = 0.05;

        public bool HoldsClock => RecordedLaps == 0 && HoldUT > StartUT && HoldUT < EndUT;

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
                + " lap=" + LapSeconds.ToString("F2", ic) + "s recorded=" + RecordedLaps.ToString(ic)
                + (HoldsClock ? " hold=" + HoldUT.ToString("F2", ic) : "");
        }
    }

    /// <summary>
    /// The leg a run flies on from its destination: the station it ends at and where the ship can wait
    /// for it. The same for a run from a station and one from the ground.
    /// </summary>
    internal sealed class StationLegOn
    {
        /// <summary>The station's timing (<see cref="StationLadder.NextConstraint"/>).</summary>
        public PhaseConstraint Station;
        /// <summary>How it passes the turned meeting point of a run from the ground; null while it is not
        /// read, and no launch meets it then.</summary>
        public StationOverhead Passes;
        /// <summary>The docked wait at the destination, unset for none.</summary>
        public StationLadderStay Stay;
        /// <summary>The leg's coast, null for none.</summary>
        public StationLadderCoast Coast;
        /// <summary>Where the leg can circle, null while it cannot.</summary>
        public CirclingDeparture Circling;
    }

    /// <summary>
    /// A leg after the first later one: the station its dock is at, and which of the ladder's later places
    /// (<see cref="StationLadderInput.Later"/>) lie on it, from <see cref="FirstPlace"/> up to, not
    /// including, <see cref="EndPlace"/>; none when the recording gives nowhere to wait.
    /// </summary>
    internal struct LadderFurtherLeg
    {
        public StationLadderStrict Station;
        public int FirstPlace, EndPlace;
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

        /// <summary>
        /// Whether a route that flies on from its destination to one more station waits docked at
        /// the destination until that station lines up. Off: its later docks are flown as recorded.
        /// It leans on the unit's second station approach (<see cref="LoopStationApproachPlan.Next"/>):
        /// the wait brings the run within 3 degrees of that station's orbit, and the approach closes
        /// the rest (plan-one-wait-schedule.md 4.4).
        /// </summary>
        internal const bool NextStationWaitsEnabled = true;

        /// <summary>The most whole laps a run stays docked beyond the recording.</summary>
        internal const long MaxExtraDockedLaps = 1024;

        // A dock this close to a stretch's edge is outside it.
        private const double StayEdgeSeconds = 1e-3;

        /// <summary>
        /// Why no lap of <paramref name="stay"/> can be changed, null when they can. Refused: no
        /// whole lap and nowhere to hold, no later dock at the start station or the next one is
        /// timed (the leg would meet it anywhere), a later dock at another station, or a wait at
        /// another station than the destination. Pure.
        /// </summary>
        internal static string RefuseStay(StationLadderInput input, in StationLadderStay stay)
        {
            if (!IsFinite(stay.StartUT) || !IsFinite(stay.EndUT) || !IsFinite(stay.LapSeconds) || !(stay.SpanSeconds > 0.0)
                || stay.EndUT - stay.StartUT >= stay.SpanSeconds)
                return StayUnusable;
            if (stay.RecordedLaps == 0 && !stay.HoldsClock)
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
                if (!EndsLaterLeg(s.Role))
                    return StayOtherStationAfter;
                returns++;
            }
            return !atDestination ? StayNotAtDestination : returns == 0 ? StayReturnNotTimed : null;
        }

        // The dock the waits after the first one are for: back at the start station, or on at the
        // next one.
        private static bool EndsLaterLeg(StationRole role) => role == StationRole.Return || role == StationRole.Next;

        // The coast of the later leg is flown after the destination dock and the docked wait and
        // before the leg's dock, and nothing docks inside it.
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
                if (!EndsLaterLeg(s.Role) || !(s.DockUT >= back.EndUT - StayEdgeSeconds))
                    return false;
            }
            return true;
        }

        // Puts the waits of the leg after the first dock on the input. With nowhere to wait before it the
        // next station cannot be met on purpose (its dock is then flown as recorded): what the recording
        // holds decides that, never the stations.
        private static void ApplyLegOn(StationLadderInput input, StationLegOn leg)
        {
            if (leg.Stay.IsSet || leg.Coast != null || leg.Circling != null)
                ApplyLaterPlaces(input, leg.Stay, leg.Coast, leg.Circling);
            // Also while the later dock is not timed: a run under way keeps the laps it was launched with.
            if (input.Later.Length > 0)
                input.CirclingBack = leg.Circling;
            input.MeetsNext = Array.Exists(input.Strict, s => s.Role == StationRole.Next && s.LaterPlaces > 0);
            if (!input.MeetsNext)
                input.Strict = Array.FindAll(input.Strict, s => s.Role != StationRole.Next);
        }

        // Puts the places a run can wait at after its first dock on the input, in recorded order,
        // and tells every strict station how many of them lie before it. Whether the leg's dock is
        // timed is a live reading, so it takes no place away: a run under way still flies the waits
        // it was launched with; new launches then fly every place as recorded.
        private static void ApplyLaterPlaces(
            StationLadderInput input, in StationLadderStay stay, StationLadderCoast back, CirclingDeparture circlingBack)
        {
            var places = new List<LadderPlace>();
            if (stay.IsSet)
            {
                input.Stay = stay;
                input.StayReason = RefuseStay(input, stay);
                if (input.StayReason == null || input.StayReason == StayReturnNotTimed)
                    places.Add(PlaceOf(stay));
                input.Later = places.ToArray();
            }
            if (back != null && IsCoastBack(input, back))
                places.Add(PlaceOf(back));
            // No laps to change docked or coasting, but the leg can circle: a place with no laps of
            // its own says which docks that circling moves.
            if (places.Count == 0 && circlingBack != null && circlingBack.StartUT > input.Strict[0].DockUT)
                places.Add(new LadderPlace
                {
                    Kind = WaitKind.CoastLaps, StartUT = circlingBack.StartUT, EndUT = circlingBack.StartUT,
                    LapSeconds = circlingBack.ShortestLapSeconds, HoldUT = double.NaN,
                });
            input.Later = places.ToArray();
            if (places.Count == 0)
                return;
            input.SpanSeconds = stay.IsSet && stay.SpanSeconds > 0.0 ? stay.SpanSeconds
                : back != null ? back.SpanSeconds : circlingBack.SpanSeconds;
            for (int j = 0; j < input.Strict.Length; j++)
                for (int i = 0; i < places.Count; i++)
                    if (input.Strict[j].DockUT > places[i].StartUT + StayEdgeSeconds)
                    {
                        input.Strict[j].LaterPlaces = i + 1;
                        input.SearchesLater = true;
                    }
        }

        private static LadderPlace PlaceOf(in StationLadderStay stay) => new LadderPlace
        {
            Kind = WaitKind.DockedLaps, StartUT = stay.StartUT, EndUT = stay.EndUT, LapSeconds = stay.LapSeconds,
            RecordedLaps = stay.RecordedLaps, MinSteps = -stay.RecordedLaps, MaxSteps = MaxExtraDockedLaps,
            HoldUT = stay.HoldsClock ? stay.HoldUT : double.NaN,
        };

        private static LadderPlace PlaceOf(StationLadderCoast coast) => new LadderPlace
        {
            Kind = WaitKind.CoastLaps, StartUT = coast.StartUT, EndUT = coast.EndUT, LapSeconds = coast.PeriodSeconds,
            RecordedLaps = coast.RecordedLaps, MinSteps = coast.MinExtraLaps, MaxSteps = coast.MaxExtraLaps,
            HoldUT = coast.HoldUT,
        };

        // The later docks of a launch that settles by itself how long it waits before each (TurnedStationsLaunch):
        // what is left at them is asked by their number, and none of them is a place of the wait search.
        private static void AddLaterStations(StationLadderInput input, IReadOnlyList<PhaseConstraint> later)
        {
            if (later.Count == 0)
                return;
            input.Strict = new[] { input.Strict[0], ToStrict(later[0], input.UT0) };
            input.FurtherLegs = new LadderFurtherLeg[later.Count - 1];
            for (int n = 0; n < input.FurtherLegs.Length; n++)
                input.FurtherLegs[n].Station = ToStrict(later[n + 1], input.UT0);
        }

        /// <summary>
        /// Puts the legs after the first later one on the input, in recorded order. A place that does not lie
        /// between the dock before its leg and the leg's own is left out: the leg then waits where it still
        /// can. The live readings take no place away, as for the first leg.
        /// </summary>
        private static void AddFurtherLegs(StationLadderInput input, IReadOnlyList<StationLegOn> legs)
        {
            if (legs == null || legs.Count == 0)
                return;
            var places = new List<LadderPlace>(input.Later);
            var further = new LadderFurtherLeg[legs.Count];
            double after = input.Strict[0].DockUT;
            for (int j = 1; j < input.Strict.Length; j++)
                after = Math.Max(after, input.Strict[j].DockUT);
            for (int i = 0; i < places.Count; i++)
                after = Math.Max(after, places[i].EndUT);
            for (int n = 0; n < further.Length; n++)
            {
                StationLegOn leg = legs[n];
                var added = new LadderFurtherLeg { Station = ToStrict(leg.Station, input.UT0, leg.Passes), FirstPlace = places.Count };
                double dockUT = added.Station.DockUT;
                if (leg.Stay.RecordedLaps > 0 || leg.Stay.HoldsClock)
                    AddBetween(places, PlaceOf(leg.Stay), ref after, dockUT);
                if (leg.Coast != null)
                    AddBetween(places, PlaceOf(leg.Coast), ref after, dockUT);
                added.EndPlace = added.Station.LaterPlaces = places.Count;
                after = Math.Max(after, dockUT);
                if (double.IsNaN(input.SpanSeconds) && places.Count > added.FirstPlace)
                    input.SpanSeconds = leg.Coast != null ? leg.Coast.SpanSeconds : leg.Stay.SpanSeconds;
                NoteWayBack(input, added.Station);
                further[n] = added;
            }
            input.FurtherLegs = further;
            input.Later = places.ToArray();
        }

        private static void AddBetween(List<LadderPlace> places, in LadderPlace place, ref double after, double dockUT)
        {
            if (!(place.StartUT >= after - StayEdgeSeconds) || !(place.EndUT <= dockUT + StayEdgeSeconds)
                || !(place.LapSeconds > 0.0) || place.MaxSteps < place.MinSteps)
                return;
            places.Add(place);
            after = place.EndUT;
        }

        // The start station read at the first dock a run comes back to it at.
        private static void NoteWayBack(StationLadderInput input, in StationLadderStrict dock)
        {
            if (dock.StationPid != input.OriginPid || input.OriginPid == 0u || double.IsNaN(dock.PeriodSeconds)
                || !double.IsNaN(input.ReturnUT))
                return;
            input.ReturnUT = dock.DockUT;
            input.ReturnBiasSeconds = dock.BiasSeconds;
            input.ReturnPeriodSeconds = dock.PeriodSeconds;
        }

        // "further=[...] " of a build line, nothing without such legs.
        private static string FormatFurtherLegs(StationLadderInput input)
        {
            if (input.FurtherLegs.Length == 0)
                return "";
            var ic = CultureInfo.InvariantCulture;
            return "further=[" + string.Join("; ", Array.ConvertAll(input.FurtherLegs, leg =>
                $"{leg.Station.StationPid.ToString(ic)} dock={leg.Station.DockUT.ToString("F2", ic)} " +
                (double.IsNaN(leg.Station.PeriodSeconds) ? "not-in-place"
                    : $"T={leg.Station.PeriodSeconds.ToString("F2", ic)}s tol={leg.Station.ToleranceSeconds.ToString("F2", ic)}s") +
                $" places={(leg.EndPlace - leg.FirstPlace).ToString(ic)}")) + "] ";
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
